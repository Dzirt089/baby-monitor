using System.Runtime.Versioning;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics.Drawables;
using Android.Media;
using Android.OS;
using Android.Util;
using BabyMonitor.Application.Abstractions.Monitoring;
using BabyMonitor.Application.Media;
using BabyMonitor.Application.Monitoring;
using BabyMonitor.Application.Platform;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Platform.Android.Notifications;
using BabyMonitor.Platform.Android.Resources;
using OperationCanceledException = System.OperationCanceledException;

namespace BabyMonitor.Platform.Android.ForegroundServices;

/// <summary>
/// Foreground service мониторинга: постоянное уведомление с ролью, состоянием и действием Stop.
/// Child объявляет тип microphone (AudioRecord), Parent — mediaPlayback (AudioTrack); с 005 phase 2
/// service владеет media-сеансом через Application-координатор и обновляет уведомление по его
/// состоянию (подключение/звук/переподключение/ошибка). Service не хранит ссылок на
/// Activity/View/ViewModel.
/// </summary>
[Service(
    Exported = false,
    ForegroundServiceType = global::Android.Content.PM.ForegroundService.TypeMicrophone
        | global::Android.Content.PM.ForegroundService.TypeMediaPlayback)]
public sealed class MonitoringForegroundService : Service
{
    /// <summary>Действие запуска foreground-сессии.</summary>
    public const string ActionStart = "BabyMonitor.ForegroundServices.action.START";

    /// <summary>Действие остановки foreground-сессии (из уведомления или host).</summary>
    public const string ActionStop = "BabyMonitor.ForegroundServices.action.STOP";

    /// <summary>Действие подтверждения тревоги Parent («Понял») из alarm-уведомления.</summary>
    public const string ActionAlarmAcknowledge = "BabyMonitor.ForegroundServices.action.ALARM_ACKNOWLEDGE";

    /// <summary>Дополнительный параметр роли при запуске.</summary>
    public const string ExtraRole = "BabyMonitor.ForegroundServices.extra.ROLE";

    private const string LogTag = "BabyMonitor.Foreground";
    private const string WakeLockTag = "babymonitor:monitoring";
    private const int NotificationId = 1001;
    private const int StopRequestCode = 1002;
    private const int OpenRequestCode = 1003;
    private const string ChannelId = "babymonitor_monitoring";
    private const string AlarmChannelId = "babymonitor_parent_alarm_v3";
    private const string AlarmChannelIdBypass = "babymonitor_parent_alarm_bypass_v3";
    private const int AlarmNotificationId = 1004;
    private const int AlarmOpenRequestCode = 1005;
    private const int AlarmAcknowledgeRequestCode = 1006;
    private const int AlarmRepeatIntervalMs = 5000;
    private const string NoMediaState = "none";

    private readonly object _sync = new();
    private readonly LocalBinder _binder;
    private PowerManager.WakeLock? _wakeLock;
    private bool _wakeLockHeld;
    private string _channelName = string.Empty;
    private string _channelDescription = string.Empty;
    private string _titleChild = string.Empty;
    private string _titleParent = string.Empty;
    private string _textRunning = string.Empty;
    private string _textConnecting = string.Empty;
    private string _textMediaFlowing = string.Empty;
    private string _textDegraded = string.Empty;
    private string _textReconnecting = string.Empty;
    private string _textStopped = string.Empty;
    private string _textParentAlarm = string.Empty;
    private string _actionStopLabel = string.Empty;
    private string _mediaFailureMessage = string.Empty;
    private string _alarmChannelName = string.Empty;
    private string _alarmChannelDescription = string.Empty;
    private string _alarmTitle = string.Empty;
    private string _alarmText = string.Empty;
    private string _alarmAcknowledgeLabel = string.Empty;
    private string _errorStartUnavailable = string.Empty;
    private string _errorMediaAdapterFailure = string.Empty;
    private Handler? _mainHandler;
    private int _destroyed;
    private ForegroundSessionSnapshot? _snapshot;
    private MonitoringMediaSession? _mediaSession;
    private CancellationTokenSource? _mediaCts;
    private Task? _mediaLifetime;
    private bool _mediaStarting;
    private int _mediaGeneration;
    private readonly ParentAlarmNotificationPolicy _parentAlarmPolicy = new();
    private bool _keepParentAlarmOnStop;
    private string? _lastNotificationFingerprint;
    private global::Android.Media.Ringtone? _alarmRingtone;
    private global::Android.OS.Handler? _alarmRepeatHandler;
    private Action? _alarmRepeatAction;
    private bool _alarmSoundStarting;
    // Поколение запуска звука: Start/Stop под _sync инкрементируют его, чтобы старт,
    // начатый до Stop, не мог присвоить/запустить Ringtone или запланировать повтор после остановки.
    private long _alarmSoundGeneration;
    // F18/D6: доступ к политике уведомлений (DND) для канала тревоги; сам сервис — Context.
    private AndroidNotificationPolicyAccess? _notificationPolicyAccess;

    /// <summary>
    /// Создаёт сервис; Android создаёт его без зависимостей приложения. Адаптер DND создаётся
    /// лениво в <see cref="OnCreate"/>, когда JNI-контекст сервиса уже полностью активен: обращение
    /// к Context.GetSystemService в конструкторе приводит к NotSupportedException активации
    /// managed-объекта на части устройств/API.
    /// </summary>
    public MonitoringForegroundService()
    {
        _binder = new LocalBinder(this);
    }

    /// <summary>Уведомление об изменении снимка; подписывается host через binder.</summary>
    public event EventHandler<ForegroundSessionSnapshot>? SnapshotChanged;

    /// <summary>Текущий снимок foreground-сессии.</summary>
    public ForegroundSessionSnapshot? Snapshot
    {
        get
        {
            lock (_sync)
            {
                return _snapshot;
            }
        }
    }

    /// <inheritdoc />
    public override IBinder? OnBind(Intent? intent) => _binder;

    /// <inheritdoc />
    public override void OnCreate()
    {
        base.OnCreate();
        _notificationPolicyAccess = new AndroidNotificationPolicyAccess(this);
        LoadStrings();
        _mainHandler = new Handler(Looper.MainLooper!);
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            CreateNotificationChannelApi26();
        }
    }

    /// <summary>
    /// Резолвит строки уведомлений и сообщений из <c>strings.xml</c> по именам из
    /// <see cref="ForegroundStringKeys"/>. Выполняется один раз в <see cref="OnCreate"/>: к этому
    /// моменту <c>Context</c> сервиса уже привязан и ресурсы доступны.
    /// </summary>
    private void LoadStrings()
    {
        _channelName = AndroidStringResources.GetRequired(this, ForegroundStringKeys.ChannelName);
        _channelDescription = AndroidStringResources.GetRequired(this, ForegroundStringKeys.ChannelDescription);
        _titleChild = AndroidStringResources.GetRequired(this, ForegroundStringKeys.TitleChild);
        _titleParent = AndroidStringResources.GetRequired(this, ForegroundStringKeys.TitleParent);
        _textRunning = AndroidStringResources.GetRequired(this, ForegroundStringKeys.TextRunning);
        _textConnecting = AndroidStringResources.GetRequired(this, ForegroundStringKeys.TextConnecting);
        _textMediaFlowing = AndroidStringResources.GetRequired(this, ForegroundStringKeys.TextMediaFlowing);
        _textDegraded = AndroidStringResources.GetRequired(this, ForegroundStringKeys.TextDegraded);
        _textReconnecting = AndroidStringResources.GetRequired(this, ForegroundStringKeys.TextReconnecting);
        _textStopped = AndroidStringResources.GetRequired(this, ForegroundStringKeys.TextStopped);
        _textParentAlarm = AndroidStringResources.GetRequired(this, ForegroundStringKeys.TextParentAlarm);
        _actionStopLabel = AndroidStringResources.GetRequired(this, ForegroundStringKeys.ActionStopLabel);
        _mediaFailureMessage = AndroidStringResources.GetRequired(this, ForegroundStringKeys.MediaFailureMessage);
        _alarmChannelName = AndroidStringResources.GetRequired(this, ForegroundStringKeys.AlarmChannelName);
        _alarmChannelDescription = AndroidStringResources.GetRequired(this, ForegroundStringKeys.AlarmChannelDescription);
        _alarmTitle = AndroidStringResources.GetRequired(this, ForegroundStringKeys.AlarmTitle);
        _alarmText = AndroidStringResources.GetRequired(this, ForegroundStringKeys.AlarmText);
        _alarmAcknowledgeLabel = AndroidStringResources.GetRequired(this, ForegroundStringKeys.AlarmAcknowledgeLabel);
        _errorStartUnavailable = AndroidStringResources.GetRequired(this, ForegroundStringKeys.ErrorStartUnavailable);
        _errorMediaAdapterFailure = AndroidStringResources.GetRequired(this, ForegroundStringKeys.ErrorMediaAdapterFailure);
    }

    /// <inheritdoc />
    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        if (intent?.Action is null)
        {
            return StartCommandResult.NotSticky;
        }

        switch (intent.Action)
        {
            case ActionStart:
                HandleStart(intent);
                break;
            case ActionStop:
                StopSession(explicitStop: true);
                break;
            case ActionAlarmAcknowledge:
                AcknowledgeParentAlarm(startId);
                break;
        }

        return StartCommandResult.NotSticky;
    }

    /// <inheritdoc />
    public override void OnDestroy()
    {
        Volatile.Write(ref _destroyed, 1);
        ReleaseWakeLock();
        _mainHandler?.RemoveCallbacksAndMessages(null);
        _mainHandler = null;
        try
        {
            StopForeground(StopForegroundFlags.Remove);
        }
        catch (Exception exception)
        {
            Log.Warn(LogTag, "StopForeground failed: " + exception.GetType().Name);
        }

        PublishTerminalIfNeeded();
        DismissParentAlarmOnStop();
        StopParentAlarmSound();
        ResetNotificationFingerprint();
        StopMediaSession();
        base.OnDestroy();
    }

    private void HandleStart(Intent intent)
    {
        var roleText = intent.GetStringExtra(ExtraRole);
        var role = roleText switch
        {
            nameof(DeviceRole.Child) => DeviceRole.Child,
            nameof(DeviceRole.Parent) => DeviceRole.Parent,
            _ => DeviceRole.Unknown
        };
        if (role is DeviceRole.Unknown)
        {
            Log.Warn(LogTag, "Foreground service start rejected: invalid role.");
            ReleaseWakeLock();
            PublishTerminalIfNeeded();
            StopSelf();
            return;
        }

        // Новый запуск не должен сохранять stale standalone alarm предыдущей упавшей сессии.
        DismissParentAlarmOnRestart();
        ResetNotificationFingerprint();
        if (role is DeviceRole.Parent)
        {
            // Канал тревоги нужен только Parent (L5); для API 24–25 каналов нет — legacy builder.
            CreateAlarmNotificationChannel();
        }

        try
        {
            var notification = BuildNotification(role, MonitoringForegroundState.Running, media: null);
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                StartForegroundApi30(notification, role);
            }
            else if (OperatingSystem.IsAndroidVersionAtLeast(29) && role is DeviceRole.Parent)
            {
                StartForegroundApi29(notification, ForegroundService.TypeMediaPlayback);
            }
            else
            {
                StartForeground(NotificationId, notification);
            }

            AcquireWakeLock();
            Publish(new ForegroundSessionSnapshot(role, MonitoringForegroundState.Running));
            StartMediaSession(role);
        }
        catch (Exception exception)
        {
            Log.Warn(LogTag, "StartForeground failed: " + exception.GetType().Name);
            ReleaseWakeLock();
            Publish(new ForegroundSessionSnapshot(
                role,
                MonitoringForegroundState.Failed,
                new Error(ForegroundSessionErrorCodes.ServiceUnavailable, _errorStartUnavailable)));
            StopSelf();
        }
    }

    /// <summary>
    /// Удерживает <see cref="WakeLockFlags.Partial"/> на время активной foreground-сессии (D20):
    /// при закрытом ИИ-гейте RTP-поток не идёт, и без явного удержания CPU система замораживает
    /// процесс в фоне. Идемпотентно; ошибка acquire не роняет сервис.
    /// </summary>
    private void AcquireWakeLock()
    {
        lock (_sync)
        {
            if (_wakeLockHeld)
            {
                return;
            }

            try
            {
                if (_wakeLock is null)
                {
                    var powerManager = (PowerManager?)GetSystemService(PowerService);
                    if (powerManager is null)
                    {
                        Log.Warn(LogTag, "Wake lock unavailable: PowerManager is null.");
                        return;
                    }

                    var wakeLock = powerManager.NewWakeLock(WakeLockFlags.Partial, WakeLockTag);
                    if (wakeLock is null)
                    {
                        Log.Warn(LogTag, "Wake lock unavailable: WakeLock is null.");
                        return;
                    }

                    // Один объект на сервис без счётчика ссылок: повторный acquire не копит счётчик,
                    // а release после StopSession/OnDestroy гарантированно снимает удержание.
                    wakeLock.SetReferenceCounted(false);
                    _wakeLock = wakeLock;
                }

                _wakeLock.Acquire();
                _wakeLockHeld = true;
            }
            catch (Exception exception)
            {
                Log.Warn(LogTag, "Wake lock acquire failed: " + exception.GetType().Name);
            }
        }
    }

    /// <summary>
    /// Отпускает PARTIAL_WAKE_LOCK, только если он был взят; идемпотентно и безопасно при ошибке
    /// release (сервис не падает, логируется только тип исключения без PII). Проверка и
    /// освобождение выполняются под тем же <see cref="_sync"/>, что и acquire; при исключении
    /// <see cref="_wakeLockHeld"/> остаётся true, чтобы повторная попытка/OnDestroy отпустили lock.
    /// </summary>
    private void ReleaseWakeLock()
    {
        lock (_sync)
        {
            if (!_wakeLockHeld)
            {
                return;
            }

            if (_wakeLock is null)
            {
                _wakeLockHeld = false;
                return;
            }

            try
            {
                if (_wakeLock.IsHeld)
                {
                    _wakeLock.Release();
                }

                _wakeLockHeld = false;
            }
            catch (Exception exception)
            {
                Log.Warn(LogTag, "Wake lock release failed: " + exception.GetType().Name);
            }
        }
    }

    private void StartMediaSession(DeviceRole role)
    {
        if (Application is not IMonitoringMediaSessionFactoryProvider provider)
        {
            PublishMediaFailure(role, new Error(
                MediaSessionErrorCodes.AdapterFailure,
                _errorMediaAdapterFailure));
            return;
        }

        CancellationTokenSource cts;
        int generation;
        Task? previous;
        lock (_sync)
        {
            if (_mediaSession is not null || _mediaStarting)
            {
                // Защита от гонки повторного ActionStart, пока идёт CreateAsync: второй старт
                // не создаёт осиротевший сеанс и не перезаписывает CTS.
                return;
            }

            _mediaStarting = true;
            generation = ++_mediaGeneration;
            cts = new CancellationTokenSource();
            _mediaCts = cts;
            previous = _mediaLifetime;
        }

        _mediaLifetime = RunMediaSessionAsync(provider, role, generation, cts, previous);
    }

    private async Task RunMediaSessionAsync(
        IMonitoringMediaSessionFactoryProvider provider,
        DeviceRole role,
        int generation,
        CancellationTokenSource cts,
        Task? previous)
    {
        var cancellationToken = cts.Token;
        MonitoringMediaSession? session = null;
        try
        {
            // Предыдущая остановка/освобождение должна завершиться раньше нового старта,
            // чтобы два сеанса не конкурировали за аудиоустройство и transport.
            await AwaitPreviousLifetimeAsync(previous).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            var created = await provider.MediaSessions.CreateAsync(role, cancellationToken).ConfigureAwait(false);
            if (!created.IsSuccess)
            {
                if (IsCurrentGeneration(generation))
                {
                    var error = created.Error!;
                    PostToMain(() => PublishMediaFailureIfCurrent(role, generation, error));
                }

                return;
            }

            session = created.Value;
            bool stale;
            lock (_sync)
            {
                stale = generation != _mediaGeneration || cancellationToken.IsCancellationRequested;
                if (!stale)
                {
                    _mediaSession = session;
                }
            }

            if (stale)
            {
                // Сеанс остановлен/перезапущен, пока шло создание: освобождаем результат.
                await DisposeMediaSessionAsync(session).ConfigureAwait(false);
                session = null;
                return;
            }

            session.Coordinator.SnapshotChanged += OnMediaSnapshotChanged;
            var started = await session.Coordinator.StartAsync(cancellationToken).ConfigureAwait(false);
            if (!started.IsSuccess)
            {
                var error = started.Error!;
                await ReleaseOwnedSessionAsync(session).ConfigureAwait(false);
                session = null;
                PostToMain(() => PublishMediaFailureIfCurrent(role, generation, error));
                return;
            }

            PostToMain(() =>
            {
                if (IsCurrentGeneration(generation))
                {
                    PublishComposed(role, MonitoringForegroundState.Running, error: null, started.Value);
                }
            });
        }
        catch (OperationCanceledException)
        {
            // Штатная остановка сервиса/сеанса: отмена во время старта media-сеанса не ошибка.
            // Если сеанс уже успел стать текущим (StopMediaSession не забирал его), освобождаем
            // его здесь, иначе он навсегда заблокирует следующий StartMediaSession.
            await ReleaseOwnedSessionAsync(session).ConfigureAwait(false);
            session = null;
            Log.Info(LogTag, "Media session start cancelled.");
        }
        catch (Exception exception)
        {
            await ReleaseOwnedSessionAsync(session).ConfigureAwait(false);
            session = null;
            Log.Warn(LogTag, "Media session start failed: " + exception.GetType().Name);
            PostToMain(() => PublishMediaFailureIfCurrent(
                role,
                generation,
                new Error(MediaSessionErrorCodes.AdapterFailure, _mediaFailureMessage)));
        }
        finally
        {
            lock (_sync)
            {
                if (generation == _mediaGeneration)
                {
                    _mediaStarting = false;
                }

                if (ReferenceEquals(_mediaCts, cts))
                {
                    _mediaCts = null;
                }
            }

            cts.Dispose();
        }
    }

    private static async Task AwaitPreviousLifetimeAsync(Task? previous)
    {
        if (previous is null)
        {
            return;
        }

        try
        {
            await previous.ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            // Задачи старта/освобождения уже логируют свои ошибки и не должны ронять новую сессию.
            Log.Warn(LogTag, "Previous media lifetime failed: " + exception.GetType().Name);
        }
    }

    private bool IsCurrentGeneration(int generation)
    {
        lock (_sync)
        {
            return generation == _mediaGeneration;
        }
    }

    private void PublishMediaFailureIfCurrent(DeviceRole role, int generation, Error error)
    {
        if (!IsCurrentGeneration(generation))
        {
            // Старт устаревшего поколения не должен завершать/портить текущую новую сессию.
            return;
        }

        PublishMediaFailure(role, error);
    }

    /// <summary>
    /// Освобождает сеанс, если он всё ещё принадлежит этому запуску (не был забран
    /// StopMediaSession). StopMediaSession, забравший сеанс, освобождает его сам через
    /// _mediaLifetime, поэтому повторный Dispose здесь не допускается.
    /// </summary>
    private async Task ReleaseOwnedSessionAsync(MonitoringMediaSession? session)
    {
        if (session is null)
        {
            return;
        }

        bool owned;
        lock (_sync)
        {
            owned = ReferenceEquals(_mediaSession, session);
            if (owned)
            {
                _mediaSession = null;
            }
        }

        if (!owned)
        {
            return;
        }

        session.Coordinator.SnapshotChanged -= OnMediaSnapshotChanged;
        await DisposeMediaSessionAsync(session).ConfigureAwait(false);
    }

    private void OnMediaSnapshotChanged(object? sender, MediaSessionSnapshot media)
    {
        PostToMain(() =>
        {
            try
            {
                if (!IsCurrentMediaSession(sender))
                {
                    return;
                }

                if (media.State is MediaSessionState.Failed)
                {
                    PublishFailedMedia(media);
                    return;
                }

                PublishComposed(media.Role, MonitoringForegroundState.Running, error: null, media);
            }
            catch (Exception exception)
            {
                Log.Warn(LogTag, "Media snapshot handling failed: " + exception.GetType().Name);
            }
        });
    }

    private bool IsCurrentMediaSession(object? sender)
    {
        lock (_sync)
        {
            return sender is not null
                && _mediaSession is not null
                && ReferenceEquals(_mediaSession.Coordinator, sender);
        }
    }

    private void PostToMain(Action action)
    {
        if (Volatile.Read(ref _destroyed) == 1)
        {
            return;
        }

        var handler = _mainHandler;
        if (handler is null)
        {
            return;
        }

        if (Looper.MyLooper() == Looper.MainLooper)
        {
            action();
            return;
        }

        handler.Post(action);
    }

    private void PublishComposed(
        DeviceRole role,
        MonitoringForegroundState state,
        Error? error,
        MediaSessionSnapshot? media)
    {
        var snapshot = new ForegroundSessionSnapshot(
            role,
            state,
            error,
            media,
            _parentAlarmPolicy.IsAcknowledged);
        Publish(snapshot);
    }

    private void PublishMediaFailure(DeviceRole role, Error error)
    {
        Publish(new ForegroundSessionSnapshot(role, MonitoringForegroundState.Failed, error));
        StopSession();
    }

    /// <summary>
    /// Публикует терминальный Failed media-снимок ВМЕСТЕ с media: UI видит ParentAlarmActive и
    /// показывает «Связь потеряна!», а high-importance alarm Parent переживает остановку сервиса.
    /// </summary>
    private void PublishFailedMedia(MediaSessionSnapshot media)
    {
        // Сессия мониторинга завершилась Failed: CPU больше не удерживаем, даже если FGS
        // остаётся ради терминальной тревоги Parent (P01).
        ReleaseWakeLock();
        var error = media.Error ?? new Error(MediaSessionErrorCodes.AdapterFailure, _mediaFailureMessage);
        var snapshot = new ForegroundSessionSnapshot(media.Role, MonitoringForegroundState.Failed, error, media);
        Publish(snapshot);

        bool keep;
        lock (_sync)
        {
            // Alarm уже поднят внутри Publish → UpdateParentLossAlarm. Решаем по фактически
            // поднятой политике: подтверждённую ранее тревогу не удерживаем.
            keep = ParentAlarmStopPolicy.ShouldRetainAlarmOnTerminalFailure(
                media.Role is DeviceRole.Parent,
                media.ParentAlarmActive,
                _parentAlarmPolicy.IsActive);
            if (keep)
            {
                _keepParentAlarmOnStop = true;
            }
        }

        if (keep)
        {
            // P01: терминальный Failed Parent с активной тревогой сохраняет foreground-сервис
            // и зацикленный Ringtone до действия «Понял» (или явной остановки/нового запуска).
            // Медиа-сеанс уже завершился — освобождаем только его ресурсы.
            StopMediaSession();
            UpdateNotification(snapshot);
            return;
        }

        StopSession();
    }

    [SupportedOSPlatform("android30.0")]
    private void StartForegroundApi30(Notification notification, DeviceRole role)
    {
        var serviceType = role is DeviceRole.Child
            ? ForegroundService.TypeMicrophone
            : ForegroundService.TypeMediaPlayback;
        StartForeground(NotificationId, notification, serviceType);
    }

    [SupportedOSPlatform("android29.0")]
    private void StartForegroundApi29(Notification notification, ForegroundService serviceType)
    {
        StartForeground(NotificationId, notification, serviceType);
    }

    private void StopSession(bool explicitStop = false)
    {
        ReleaseWakeLock();
        try
        {
            StopForeground(StopForegroundFlags.Remove);
        }
        catch (Exception exception)
        {
            Log.Warn(LogTag, "StopForeground failed: " + exception.GetType().Name);
        }

        PublishTerminalIfNeeded();
        DismissParentAlarmOnStop(explicitStop);
        ResetNotificationFingerprint();
        StopMediaSession();
        StopSelf();
    }

    private void StopMediaSession()
    {
        MonitoringMediaSession? session;
        CancellationTokenSource? cts;
        lock (_sync)
        {
            Interlocked.Increment(ref _mediaGeneration);
            session = _mediaSession;
            _mediaSession = null;
            cts = _mediaCts;
            _mediaCts = null;
            _mediaStarting = false;
        }

        if (session is not null)
        {
            session.Coordinator.SnapshotChanged -= OnMediaSnapshotChanged;
            _mediaLifetime = DisposeMediaSessionAsync(session, _mediaLifetime);
        }

        if (cts is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException exception)
        {
            // CTS уже отменён/освобождён параллельной остановкой — штатно, повторная отмена не нужна.
            Log.Warn(LogTag, "Media cancellation source already disposed: " + exception.GetType().Name);
        }
        // Освобождает CTS владелец — finally в RunMediaSessionAsync после завершения старта.
    }

    /// <summary>
    /// Освобождает media-сеанс best-effort: сбой Dispose не должен подменять исход сеанса и
    /// блокировать освобождение остальных ресурсов (Application без logging). Предыдущая
    /// операция освобождения наблюдается, чтобы задача не терялась.
    /// </summary>
    private static async Task DisposeMediaSessionAsync(MonitoringMediaSession session, Task? previous = null)
    {
        if (previous is not null)
        {
            try
            {
                await previous.ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                Log.Warn(LogTag, "Previous media dispose failed: " + exception.GetType().Name);
            }
        }

        try
        {
            await session.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            // Best effort: см. XML-doc. Логируем только тип, без секретов/PII/аудио.
            Log.Warn(LogTag, "Media session dispose failed: " + exception.GetType().Name);
        }
    }

    private void PublishTerminalIfNeeded()
    {
        ForegroundSessionSnapshot? current = Snapshot;
        if (current is null || current.IsTerminal)
        {
            return;
        }

        Publish(new ForegroundSessionSnapshot(current.Role, MonitoringForegroundState.Stopped));
    }

    private void Publish(ForegroundSessionSnapshot snapshot)
    {
        lock (_sync)
        {
            _snapshot = snapshot;
        }

        if (snapshot.State is MonitoringForegroundState.Running)
        {
            UpdateNotification(snapshot);
        }

        UpdateParentLossAlarm(snapshot);
        var subscribers = SnapshotChanged;
        if (subscribers is null)
        {
            return;
        }

        foreach (var subscriber in subscribers.GetInvocationList())
        {
            try
            {
                ((EventHandler<ForegroundSessionSnapshot>)subscriber)(this, snapshot);
            }
            catch (Exception exception)
            {
                // Исключение одного подписчика не должно ронять сервис и лишать события остальных.
                Log.Warn(LogTag, "Snapshot subscriber failed: " + exception.GetType().Name);
            }
        }
    }

    private void UpdateNotification(ForegroundSessionSnapshot snapshot)
    {
        var fingerprint = BuildNotificationFingerprint(snapshot);
        lock (_sync)
        {
            if (string.Equals(_lastNotificationFingerprint, fingerprint, StringComparison.Ordinal))
            {
                // Live-refresh snapshot (~1 раз/с): визуально ничего не изменилось — не дёргаем Notify.
                return;
            }
        }

        try
        {
            var notification = BuildNotification(
                snapshot.Role,
                snapshot.State,
                snapshot.Media,
                snapshot.ParentAlarmAcknowledged);
            var manager = (NotificationManager?)GetSystemService(NotificationService);
            if (manager is null)
            {
                return;
            }

            manager.Notify(NotificationId, notification);
            lock (_sync)
            {
                _lastNotificationFingerprint = fingerprint;
            }
        }
        catch (Exception exception)
        {
            Log.Warn(LogTag, "Notification update failed: " + exception.GetType().Name);
        }
    }

    /// <summary>
    /// Безопасный fingerprint постоянного уведомления: роль, foreground-состояние, media-состояние,
    /// флаг alarm/ack Parent и код ошибки media. Не содержит секретов, аудио, сообщений ошибок и PII.
    /// </summary>
    private static string BuildNotificationFingerprint(ForegroundSessionSnapshot snapshot)
    {
        var mediaState = snapshot.Media?.State.ToString() ?? NoMediaState;
        var parentAlarm = snapshot.Media?.ParentAlarmActive == true ? "alarm" : "no-alarm";
        var parentAlarmAck = snapshot.ParentAlarmAcknowledged ? "ack" : "no-ack";
        var errorCode = snapshot.Media?.Error?.Code ?? string.Empty;
        return string.Concat(
            snapshot.Role.ToString(),
            "|",
            snapshot.State.ToString(),
            "|",
            mediaState,
            "|",
            parentAlarm,
            "|",
            parentAlarmAck,
            "|",
            errorCode);
    }

    /// <summary>Сбрасывает fingerprint, чтобы следующий Running snapshot гарантированно обновил уведомление.</summary>
    private void ResetNotificationFingerprint()
    {
        lock (_sync)
        {
            _lastNotificationFingerprint = null;
        }
    }

    [SupportedOSPlatform("android26.0")]
    private void CreateNotificationChannelApi26()
    {
        var manager = (NotificationManager?)GetSystemService(NotificationService);
        if (manager is null)
        {
            return;
        }

        var channel = new NotificationChannel(ChannelId, _channelName, NotificationImportance.Low)
        {
            Description = _channelDescription
        };
        channel.SetShowBadge(false);
        manager.CreateNotificationChannel(channel);
    }

    /// <summary>
    /// Создаёт отдельный high-importance канал тревоги (вибрация, БЕЗ звука) только для Parent:
    /// звук проигрывает сам сервис, чтобы не было двойного звука канала и Ringtone.
    /// Best-effort: отсутствие права на вибрацию не должно ломать foreground service.
    /// </summary>
    /// <remarks>
    /// Device-only: вибрация/DND канала не покрыты unit-тестами Platform.Android;
    /// android.permission.VIBRATE объявлен в манифесте и проверяется AndroidManifestTests.
    /// Для API 24–25 каналов нет — используется legacy builder.
    /// </remarks>
    private void CreateAlarmNotificationChannel()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            return;
        }

        try
        {
            CreateAlarmNotificationChannelApi26();
        }
        catch (Exception exception)
        {
            Log.Warn(LogTag, "Alarm channel creation failed: " + exception.GetType().Name);
        }
    }

    [SupportedOSPlatform("android26.0")]
    private void CreateAlarmNotificationChannelApi26()
    {
        var manager = (NotificationManager?)GetSystemService(NotificationService);
        if (manager is null)
        {
            return;
        }

        // Базовый канал без bypass создаём всегда: Android не сбрасывает bypassDnd у уже
        // созданного канала, поэтому при отзыве доступа alarm должен иметь готовый канал
        // без обхода DND.
        EnsureBaseAlarmChannelApi26(manager);

        var channelId = GetAlarmChannelId();
        if (string.Equals(channelId, AlarmChannelId, StringComparison.Ordinal))
        {
            // Доступ к политике уведомлений не выдан: выбранный канал уже создан выше.
            return;
        }

        var channel = new NotificationChannel(
            channelId,
            _alarmChannelName,
            NotificationImportance.High)
        {
            Description = _alarmChannelDescription
        };
        ConfigureAlarmChannel(channel);
        // F18/D6: обход Do Not Disturb — только в отдельном канале с другим id: Android
        // не меняет bypassDnd у существующего канала, поэтому два id нужны, чтобы отзыв
        // доступа переключал на канал без обхода.
        if (string.Equals(channelId, AlarmChannelIdBypass, StringComparison.Ordinal))
        {
            channel.SetBypassDnd(true);
        }

        manager.CreateNotificationChannel(channel);
    }

    [SupportedOSPlatform("android26.0")]
    private void EnsureBaseAlarmChannelApi26(NotificationManager manager)
    {
        var channel = new NotificationChannel(
            AlarmChannelId,
            _alarmChannelName,
            NotificationImportance.High)
        {
            Description = _alarmChannelDescription
        };
        ConfigureAlarmChannel(channel);
        manager.CreateNotificationChannel(channel);
    }

    [SupportedOSPlatform("android26.0")]
    private static void ConfigureAlarmChannel(NotificationChannel channel)
    {
        channel.EnableVibration(true);
        channel.EnableLights(true);
        channel.SetShowBadge(true);
        // Без звука канала: Ringtone/повтор играем сами, иначе звук наложится дважды.
        channel.SetSound(null, null);
    }

    private string GetAlarmChannelId() =>
        _notificationPolicyAccess?.IsGranted() == true
            ? AlarmChannelIdBypass
            : AlarmChannelId;

    /// <summary>
    /// Transition-based тревога Parent: high-importance уведомление поднимается только на
    /// false→true и снимается на true→false/остановке; каждый SnapshotChanged не спамит.
    /// ParentAlarmActive учитывается независимо от состояния: терминальный Failed Parent тоже
    /// показывает alarm (уведомление остаётся standalone после остановки сервиса).
    /// </summary>
    /// <remarks>
    /// Device-only: путь уведомлений Platform.Android не покрыт unit-тестами (нет test infra);
    /// звук, вибрация, heads-up и Do Not Disturb проверяются на устройстве. android.permission.VIBRATE
    /// объявлен в манифесте; без системного права уведомление деградирует best-effort.
    /// </remarks>
    private void UpdateParentLossAlarm(ForegroundSessionSnapshot snapshot)
    {
        var isActive = snapshot.Role is DeviceRole.Parent && snapshot.Media?.ParentAlarmActive is true;

        ParentAlarmNotificationAction action;
        lock (_sync)
        {
            action = _parentAlarmPolicy.Update(isActive);
            if (action is ParentAlarmNotificationAction.Cancel && snapshot.State is MonitoringForegroundState.Running)
            {
                // Успешное восстановление: отложенное сохранение alarm больше не нужно.
                _keepParentAlarmOnStop = false;
            }
        }

        if (action is ParentAlarmNotificationAction.Raise)
        {
            ShowParentAlarmNotification();
        }
        else if (action is ParentAlarmNotificationAction.Cancel)
        {
            StopParentAlarmSound();
            bool keep;
            lock (_sync)
            {
                keep = _keepParentAlarmOnStop;
            }

            if (!keep)
            {
                CancelParentAlarmNotification();
            }
        }
    }

    /// <summary>
    /// Подтверждение тревоги Parent через binder (host вызывает привязанный сервис, не
    /// <c>StartService</c>, чтобы не запускать сервис из фона на Android 8+). Идемпотентно;
    /// привязанный сервис не останавливаем через <c>StopSelf()</c> — его жизненным циклом
    /// управляет привязка host, а вызов StopSelf на сервисе, созданном только bind'ом
    /// (AutoCreate) без foreground-сессии, недопустим на Android 8+.
    /// </summary>
    public void AcknowledgeParentAlarm()
    {
        AcknowledgeParentAlarmCore(stopSelf: null);
    }

    /// <summary>
    /// Пользователь подтвердил тревогу «Понял»: останавливает звук, снимает alarm-уведомление
    /// и фиксирует подтверждение в политике, чтобы та же тревога не переподнималась до false→true/Reset.
    /// Идемпотентно для standalone alarm после перезапуска сервиса (политика пуста — снимаем
    /// stale-уведомление и останавливаем сервис, поднятый только этим action).
    /// </summary>
    private void AcknowledgeParentAlarm(int startId)
    {
        AcknowledgeParentAlarmCore(stopSelf: () => StopSelf(startId));
    }

    private void AcknowledgeParentAlarmCore(Action? stopSelf)
    {
        ParentAlarmNotificationAction action;
        ForegroundSessionSnapshot? acknowledgedSnapshot = null;
        bool foregroundRunning;
        bool ownsSession;
        bool retainedTerminalAlarm;
        lock (_sync)
        {
            retainedTerminalAlarm = _keepParentAlarmOnStop;
            action = _parentAlarmPolicy.Acknowledge();
            _keepParentAlarmOnStop = false;
            ownsSession = _snapshot is not null;
            foregroundRunning = _snapshot is { State: MonitoringForegroundState.Running };
            if (foregroundRunning
                && _parentAlarmPolicy.IsAcknowledged
                && _snapshot is { } current)
            {
                acknowledgedSnapshot = new ForegroundSessionSnapshot(
                    current.Role,
                    current.State,
                    current.Error,
                    current.Media,
                    parentAlarmAcknowledged: true);
            }
        }

        // Cancel — активная тревога закрыта «Понял». None при живом foreground-сервисе —
        // тревога уже подтверждена или её нет: ничего не трогаем, чтобы не задеть новую
        // тревогу/звук. None на не-foreground сервисе — stale standalone alarm после StopSelf
        // или action на уже остановленной сессии: снимаем уведомление и звук.
        if (action is ParentAlarmNotificationAction.Cancel || !foregroundRunning)
        {
            StopParentAlarmSound();
            CancelAlarmNotificationOnly();
        }

        if (acknowledgedSnapshot is not null)
        {
            Publish(acknowledgedSnapshot);
        }

        if (!foregroundRunning)
        {
            if (retainedTerminalAlarm && ownsSession)
            {
                // P01: терминальный Failed Parent удерживал foreground-сервис и Ringtone до
                // «Понял»; подтверждение снимает постоянное уведомление и останавливает сервис.
                StopSession();
            }
            else
            {
                stopSelf?.Invoke();
            }
        }
    }

    /// <summary>Показывает alarm-уведомление и запускает повторяющийся звук best-effort.</summary>
    private void ShowParentAlarmNotification()
    {
        // Пересоздаём канал перед тревогой: доступ к политике DND мог быть выдан уже после
        // запуска сервиса, и тогда bypass должен примениться до показа alarm.
        CreateAlarmNotificationChannel();
        try
        {
            var manager = (NotificationManager?)GetSystemService(NotificationService);
            manager?.Notify(AlarmNotificationId, BuildParentAlarmNotification());
        }
        catch (Exception exception)
        {
            Log.Warn(LogTag, "Parent alarm notification failed: " + exception.GetType().Name);
        }

        StartParentAlarmSound();
    }

    /// <summary>Снимает alarm-уведомление и сбрасывает флаг; идемпотентно.</summary>
    private void CancelParentAlarmNotification()
    {
        lock (_sync)
        {
            _parentAlarmPolicy.Reset();
        }

        StopParentAlarmSound();
        CancelAlarmNotificationOnly();
    }

    /// <summary>
    /// Остановка сессии: терминальный Failed Parent с активной тревогой сохраняет звук и
    /// standalone alarm-уведомление до действия «Понял» (P01); явная остановка и bind-only
    /// экземпляр обрабатываются по плану <see cref="ParentAlarmStopPolicy"/>. При уничтожении
    /// сервиса (<see cref="OnDestroy"/>) звук всё равно останавливается — играть его больше некому.
    /// </summary>
    private void DismissParentAlarmOnStop()
    {
        bool keep;
        bool ownedSession;
        lock (_sync)
        {
            keep = _keepParentAlarmOnStop;
            ownedSession = _snapshot is not null;
        }

        var plan = ParentAlarmStopPolicy.DecideDismiss(keep, ownedSession, explicitStop: false);
        if (plan.StopSound)
        {
            StopParentAlarmSound();
        }

        if (plan.ResetPolicy)
        {
            _parentAlarmPolicy.Reset();
        }

        if (!ownedSession)
        {
            // Bind-only экземпляр сервиса не владел сессией и не должен снимать standalone alarm.
            return;
        }

        if (plan.CancelNotification)
        {
            CancelAlarmNotificationOnly();
        }
    }

    /// <summary>
    /// Явная остановка (ActionStop, например после «Забыть устройство»): снимает standalone
    /// alarm даже на экземпляре без owned-сессии (<c>_snapshot == null</c>) и игнорирует keep
    /// терминального Failed Parent, потому что пользователь явно остановил сессию.
    /// </summary>
    private void DismissParentAlarmOnStop(bool explicitStop)
    {
        if (!explicitStop)
        {
            DismissParentAlarmOnStop();
            return;
        }

        lock (_sync)
        {
            _keepParentAlarmOnStop = false;
        }

        var plan = ParentAlarmStopPolicy.DecideDismiss(keepAlarmOnStop: false, ownsSession: true, explicitStop: true);
        if (plan.StopSound)
        {
            StopParentAlarmSound();
        }

        if (plan.ResetPolicy)
        {
            _parentAlarmPolicy.Reset();
        }

        if (plan.CancelNotification)
        {
            CancelAlarmNotificationOnly();
        }
    }

    /// <summary>Новый запуск сервиса: stale standalone alarm предыдущей сессии снимается.</summary>
    private void DismissParentAlarmOnRestart()
    {
        lock (_sync)
        {
            _keepParentAlarmOnStop = false;
        }

        var plan = ParentAlarmStopPolicy.DecideDismiss(keepAlarmOnStop: false, ownsSession: true, explicitStop: true);
        if (plan.StopSound)
        {
            StopParentAlarmSound();
        }

        if (plan.ResetPolicy)
        {
            _parentAlarmPolicy.Reset();
        }

        if (plan.CancelNotification)
        {
            CancelAlarmNotificationOnly();
        }
    }

    /// <summary>
    /// Запускает повторяющийся звук тревоги: Alarm-сигнал (fallback Notification) с USAGE_ALARM.
    /// API 28+ использует встроенный looping Ringtone; API 24–27 перезапускает его по Handler
    /// каждые 5 секунд. Повторный вызов не плодит несколько Ringtone.
    /// </summary>
    private void StartParentAlarmSound()
    {
        long generation;
        lock (_sync)
        {
            // Атомарная проверка-и-захват под _sync: два одновременных вызова не должны
            // создать два Ringtone/Handler; второй выходит сразу, не дожидаясь конца старта.
            if (_alarmSoundStarting || _alarmRingtone is not null || _alarmRepeatHandler is not null)
            {
                return;
            }

            _alarmSoundStarting = true;
            generation = ++_alarmSoundGeneration;
        }

        try
        {
            // API 28+: Ringtone.IsLooping зацикливает сам сигнал; на 24–27 его нет — повтор через Handler.
            if (OperatingSystem.IsAndroidVersionAtLeast(28))
            {
                var ringtone = ResolveAlarmRingtone();
                if (ringtone is null)
                {
                    Log.Warn(LogTag, "Parent alarm ringtone unavailable.");
                    return;
                }

                try
                {
                    var attributes = CreateAlarmAudioAttributes();
                    if (attributes is not null)
                    {
                        ringtone.AudioAttributes = attributes;
                    }
                    ringtone.Looping = true;

                    // Присваивание и Play() атомарны под _sync и сверяются с поколением:
                    // если Stop успел между захватом и этим блоком, ringtone не запускается.
                    bool stale;
                    lock (_sync)
                    {
                        stale = _alarmSoundGeneration != generation || _alarmRingtone is not null;
                        if (!stale)
                        {
                            _alarmRingtone = ringtone;
                            ringtone.Play();
                        }
                    }

                    if (stale)
                    {
                        ringtone.Stop();
                        ringtone.Dispose();
                    }
                }
                catch
                {
                    try
                    {
                        ringtone.Stop();
                        ringtone.Dispose();
                    }
                    catch (Exception exception)
                    {
                        Log.Warn(LogTag, "Parent alarm ringtone cleanup failed: " + exception.GetType().Name);
                    }
                    throw;
                }

                return;
            }

            var legacyRingtone = ResolveAlarmRingtone();
            if (legacyRingtone is null)
            {
                Log.Warn(LogTag, "Parent alarm ringtone unavailable.");
                return;
            }

            try
            {
                var legacyAttributes = CreateAlarmAudioAttributes();
                if (legacyAttributes is not null)
                {
                    legacyRingtone.AudioAttributes = legacyAttributes;
                }

                bool stale;
                lock (_sync)
                {
                    stale = _alarmSoundGeneration != generation || _alarmRingtone is not null;
                    if (!stale)
                    {
                        _alarmRingtone = legacyRingtone;
                        legacyRingtone.Play();
                    }
                }

                if (stale)
                {
                    legacyRingtone.Stop();
                    legacyRingtone.Dispose();
                    return;
                }
            }
            catch
            {
                try
                {
                    legacyRingtone.Stop();
                    legacyRingtone.Dispose();
                }
                catch (Exception exception)
                {
                    Log.Warn(LogTag, "Parent alarm ringtone cleanup failed: " + exception.GetType().Name);
                }
                throw;
            }

            var handler = new global::Android.OS.Handler(global::Android.OS.Looper.MainLooper!);
            Action? repeat = null;
            repeat = () =>
            {
                global::Android.Media.Ringtone? current;
                lock (_sync)
                {
                    current = _alarmSoundGeneration == generation && ReferenceEquals(_alarmRepeatAction, repeat)
                        ? _alarmRingtone
                        : null;
                }

                if (current is null)
                {
                    return;
                }

                var stopwatch = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    current.Stop();
                    current.Play();

                    // Перепланирование: Handler.PostDelayed с measured delay держит ~5 с между сигналами.
                    // PostDelayed снова под _sync: если Stop успел раньше, повтор не останется запланированным.
                    lock (_sync)
                    {
                        if (_alarmSoundGeneration == generation && ReferenceEquals(_alarmRepeatAction, repeat))
                        {
                            handler.PostDelayed(repeat!, Math.Max(0, AlarmRepeatIntervalMs - (int)stopwatch.ElapsedMilliseconds));
                        }
                    }
                }
                catch (Exception exception)
                {
                    Log.Warn(LogTag, "Parent alarm sound repeat failed: " + exception.GetType().Name);
                }
            };

            bool cancelledBeforeSchedule;
            lock (_sync)
            {
                cancelledBeforeSchedule = _alarmSoundGeneration != generation;
                if (!cancelledBeforeSchedule)
                {
                    _alarmRepeatHandler = handler;
                    _alarmRepeatAction = repeat;
                }
            }

            if (!cancelledBeforeSchedule)
            {
                // PostDelayed только когда handler/action уже видимы Stop под _sync:
                // иначе Stop не снимет запланированный повтор.
                handler.PostDelayed(repeat, AlarmRepeatIntervalMs);
            }
        }
        catch (Exception exception)
        {
            Log.Warn(LogTag, "Parent alarm sound start failed: " + exception.GetType().Name);
            StopParentAlarmSound();
        }
        finally
        {
            lock (_sync)
            {
                // Сбрасываем флаг старта только для своего поколения, не затирая новый старт.
                if (_alarmSoundGeneration == generation)
                {
                    _alarmSoundStarting = false;
                }
            }
        }
    }

    /// <summary>Останавливает и освобождает звук тревоги и повтор; идемпотентно.</summary>
    private void StopParentAlarmSound()
    {
        global::Android.Media.Ringtone? ringtone;
        global::Android.OS.Handler? handler;
        Action? repeat;
        lock (_sync)
        {
            ringtone = _alarmRingtone;
            _alarmRingtone = null;
            handler = _alarmRepeatHandler;
            _alarmRepeatHandler = null;
            repeat = _alarmRepeatAction;
            _alarmRepeatAction = null;
            _alarmSoundStarting = false;
            // Инвалидируем текущий старт: его Ringtone/Handler не будут присвоены после этой остановки.
            _alarmSoundGeneration++;
        }

        if (handler is not null && repeat is not null)
        {
            try
            {
                handler.RemoveCallbacks(repeat);
            }
            catch (Exception exception)
            {
                Log.Warn(LogTag, "Parent alarm sound timer stop failed: " + exception.GetType().Name);
            }
        }

        if (ringtone is null)
        {
            return;
        }

        try
        {
            if (ringtone.IsPlaying)
            {
                ringtone.Stop();
            }
        }
        catch (Exception exception)
        {
            Log.Warn(LogTag, "Parent alarm ringtone stop failed: " + exception.GetType().Name);
        }

        try
        {
            ringtone.Dispose();
        }
        catch (Exception exception)
        {
            Log.Warn(LogTag, "Parent alarm ringtone dispose failed: " + exception.GetType().Name);
        }
    }

    private global::Android.Media.Ringtone? ResolveAlarmRingtone()
    {
        var uri = RingtoneManager.GetDefaultUri(RingtoneType.Alarm)
            ?? RingtoneManager.GetDefaultUri(RingtoneType.Notification);
        if (uri is null)
        {
            return null;
        }

        return RingtoneManager.GetRingtone(this, uri);
    }

    private AudioAttributes? CreateAlarmAudioAttributes()
    {
        var builder = new AudioAttributes.Builder();
        builder.SetUsage(AudioUsageKind.Alarm);
        builder.SetContentType(AudioContentType.Sonification);
        var attributes = builder.Build();
        builder.Dispose();
        return attributes;
    }

    private void CancelAlarmNotificationOnly()
    {
        try
        {
            var manager = (NotificationManager?)GetSystemService(NotificationService);
            manager?.Cancel(AlarmNotificationId);
        }
        catch (Exception exception)
        {
            Log.Warn(LogTag, "Parent alarm cancel failed: " + exception.GetType().Name);
        }
    }

    private Notification BuildParentAlarmNotification()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            return BuildParentAlarmNotificationApi26();
        }

        return BuildParentAlarmNotificationLegacy();
    }

    [SupportedOSPlatform("android26.0")]
    private Notification BuildParentAlarmNotificationApi26() =>
        PopulateParentAlarmNotification(new Notification.Builder(this, GetAlarmChannelId()));

    private Notification BuildParentAlarmNotificationLegacy()
    {
#pragma warning disable CA1422 // Legacy builder нужен для API 24–25 (minSdk 24).
        var builder = new Notification.Builder(this);
        // Только вибрация: звук играем сами через Ringtone, иначе был бы двойной сигнал.
        builder.SetDefaults(NotificationDefaults.Vibrate);
        builder.SetPriority((int)NotificationPriority.High);
#pragma warning restore CA1422
        return PopulateParentAlarmNotification(builder);
    }

    private Notification PopulateParentAlarmNotification(Notification.Builder builder)
    {
        // P02: alarm ведёт на MonitoringActivity активной сессии с ролью Parent через общий
        // action (как постоянное уведомление), а не на launcher/MainActivity с выбором роли.
        var openSessionIntent = new Intent(MonitoringIntentKeys.OpenMonitoringAction);
        if (!string.IsNullOrWhiteSpace(PackageName))
        {
            openSessionIntent.SetPackage(PackageName);
            openSessionIntent.PutExtra(MonitoringIntentKeys.Role, DeviceRole.Parent.ToString());
            var openPendingIntent = PendingIntent.GetActivity(
                this,
                AlarmOpenRequestCode,
                openSessionIntent,
                PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
            builder.SetContentIntent(openPendingIntent);
            // F18/D6 / review I-1: на Android 14+ (API 34+) USE_FULL_SCREEN_INTENT — special access.
            // Без выданного доступа не считаем full-screen доступным и не вызываем SetFullScreenIntent:
            // alarm остаётся high-importance heads-up, сервис не падает.
            if (_notificationPolicyAccess?.CanUseFullScreenIntent() != false)
            {
                builder.SetFullScreenIntent(openPendingIntent, true);
            }
            else
            {
                Log.Warn(LogTag, "Full-screen intent access not granted; alarm stays heads-up.");
            }
        }

        var acknowledgeIntent = new Intent(this, typeof(MonitoringForegroundService))
            .SetAction(ActionAlarmAcknowledge);
        var acknowledgePendingIntent = PendingIntent.GetService(
            this,
            AlarmAcknowledgeRequestCode,
            acknowledgeIntent,
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);

        builder
            .SetContentTitle(_alarmTitle)
            .SetContentText(_alarmText)
            .SetSmallIcon(global::Android.Resource.Drawable.IcDialogAlert)
            .SetAutoCancel(false)
            .SetOngoing(true)
            .SetCategory(Notification.CategoryAlarm);

        builder.AddAction(new Notification.Action.Builder(
            Icon.CreateWithResource(this, global::Android.Resource.Drawable.IcDialogAlert),
            _alarmAcknowledgeLabel,
            acknowledgePendingIntent).Build());

        return builder.Build();
    }

    private Notification BuildNotification(
        DeviceRole role,
        MonitoringForegroundState state,
        MediaSessionSnapshot? media,
        bool parentAlarmAcknowledged = false)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            return BuildNotificationApi26(role, state, media, parentAlarmAcknowledged);
        }

        return BuildNotificationLegacy(role, state, media, parentAlarmAcknowledged);
    }

    [SupportedOSPlatform("android26.0")]
    private Notification BuildNotificationApi26(
        DeviceRole role,
        MonitoringForegroundState state,
        MediaSessionSnapshot? media,
        bool parentAlarmAcknowledged) =>
        PopulateNotification(new Notification.Builder(this, ChannelId), role, state, media, parentAlarmAcknowledged);

    private Notification BuildNotificationLegacy(
        DeviceRole role,
        MonitoringForegroundState state,
        MediaSessionSnapshot? media,
        bool parentAlarmAcknowledged)
    {
#pragma warning disable CA1422 // Legacy builder нужен для API 24–25 (minSdk 24).
        return PopulateNotification(new Notification.Builder(this), role, state, media, parentAlarmAcknowledged);
#pragma warning restore CA1422
    }

    private string GetNotificationText(
        MonitoringForegroundState state,
        MediaSessionSnapshot? media,
        bool parentAlarmAcknowledged)
    {
        if (media is not null)
        {
            if (media.Role is DeviceRole.Parent && media.ParentAlarmActive && !parentAlarmAcknowledged)
            {
                return _textParentAlarm;
            }

            return media.State switch
            {
                MediaSessionState.MediaFlowing => _textMediaFlowing,
                MediaSessionState.Degraded => _textDegraded,
                MediaSessionState.Reconnecting => _textReconnecting,
                MediaSessionState.Failed => _textStopped,
                MediaSessionState.Stopped => _textStopped,
                MediaSessionState.Idle => state is MonitoringForegroundState.Running ? _textRunning : _textStopped,
                _ => _textConnecting
            };
        }

        return state is MonitoringForegroundState.Running ? _textRunning : _textStopped;
    }

    private Notification PopulateNotification(
        Notification.Builder builder,
        DeviceRole role,
        MonitoringForegroundState state,
        MediaSessionSnapshot? media,
        bool parentAlarmAcknowledged)
    {
        // F19: contentIntent ведёт на экран активной сессии с её ролью, а не на выбор роли.
        // Слой Platform.Android не ссылается на App, поэтому адресация — через общий action
        // MonitoringIntentKeys.OpenMonitoringAction и package приложения.
        var openSessionIntent = new Intent(MonitoringIntentKeys.OpenMonitoringAction);
        if (!string.IsNullOrWhiteSpace(PackageName))
        {
            openSessionIntent.SetPackage(PackageName);
            openSessionIntent.PutExtra(MonitoringIntentKeys.Role, role.ToString());
            builder.SetContentIntent(PendingIntent.GetActivity(
                this,
                OpenRequestCode,
                openSessionIntent,
                PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent));
        }

        var stopIntent = new Intent(this, typeof(MonitoringForegroundService)).SetAction(ActionStop);
        var stopPendingIntent = PendingIntent.GetService(
            this,
            StopRequestCode,
            stopIntent,
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);

        builder
            .SetContentTitle(role is DeviceRole.Child ? _titleChild : _titleParent)
            .SetContentText(GetNotificationText(state, media, parentAlarmAcknowledged))
            .SetSmallIcon(global::Android.Resource.Drawable.IcDialogInfo)
            .SetOngoing(state is MonitoringForegroundState.Running)
            .SetOnlyAlertOnce(true)
            .SetShowWhen(false);

        if (OperatingSystem.IsAndroidVersionAtLeast(31))
        {
            // Android 12+ иначе может отложить foreground-уведомление (и Stop) до ~10 секунд.
            builder.SetForegroundServiceBehavior((int)NotificationForegroundService.Immediate);
        }

        builder.AddAction(new Notification.Action.Builder(
            Icon.CreateWithResource(this, global::Android.Resource.Drawable.IcDialogInfo),
            _actionStopLabel,
            stopPendingIntent).Build());

        return builder.Build();
    }

    /// <summary>
    /// Binder для host-адаптера: отдаёт снимок и событие изменения, не раскрывая Activity.
    /// </summary>
    public sealed class LocalBinder : Binder
    {
        internal LocalBinder(MonitoringForegroundService service)
        {
            Service = service;
        }

        /// <summary>Сервис, к которому привязан host.</summary>
        public MonitoringForegroundService Service { get; }
    }
}
