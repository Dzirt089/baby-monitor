using System.Threading.Tasks;
using Android.App;
using Android.Content;
using Android.OS;
using Android.Util;
using BabyMonitor.Application.Abstractions.Discovery;
using BabyMonitor.Application.Abstractions.Monitoring;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Platform.Android.Resources;

namespace BabyMonitor.Platform.Android.ForegroundServices;

/// <summary>
/// Android-адаптер foreground-сессии: запускает/останавливает MonitoringForegroundService и
/// наблюдает его immutable снимки через binder. Требует видимую Activity (явное действие
/// пользователя) и разрешение на уведомления.
/// </summary>
public sealed class AndroidForegroundSessionHost : IForegroundSessionHost, IDisposable
{
    private const string LogTag = "BabyMonitor.Foreground";
    private const int StartTimeoutSeconds = 10;

    private static readonly TimeSpan BindTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(5);

    private readonly Context _context;
    private readonly INotificationPermission _notificationPermission;
    private readonly IMicrophonePermission _microphonePermission;
    private readonly ILocalNetworkPermission _localNetworkPermission;
    private readonly IActivityVisibility _activityVisibility;
    private readonly object _sync = new();
    private readonly ServiceConnection _connection;

    private MonitoringForegroundService? _service;
    private TaskCompletionSource<Result<MonitoringForegroundService>>? _bindCompletion;
    private ForegroundSessionSnapshot? _current;
    private int _disposed;

    /// <summary>Создаёт host foreground-сессии.</summary>
    /// <param name="context">Android context приложения.</param>
    /// <param name="notificationPermission">Порт разрешения на уведомления.</param>
    /// <param name="microphonePermission">Порт разрешения на микрофон (используется только Child).</param>
    /// <param name="localNetworkPermission">Порт разрешения на локальную сеть (Android 16+).</param>
    /// <param name="activityVisibility">Провайдер видимости Activity.</param>
    public AndroidForegroundSessionHost(
        Context context,
        INotificationPermission notificationPermission,
        IMicrophonePermission microphonePermission,
        ILocalNetworkPermission localNetworkPermission,
        IActivityVisibility activityVisibility)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(notificationPermission);
        ArgumentNullException.ThrowIfNull(microphonePermission);
        ArgumentNullException.ThrowIfNull(localNetworkPermission);
        ArgumentNullException.ThrowIfNull(activityVisibility);
        _context = context.ApplicationContext ?? context;
        _notificationPermission = notificationPermission;
        _microphonePermission = microphonePermission;
        _localNetworkPermission = localNetworkPermission;
        _activityVisibility = activityVisibility;
        _connection = new ServiceConnection(this);
    }

    /// <inheritdoc />
    public ForegroundSessionSnapshot? Current
    {
        get
        {
            lock (_sync)
            {
                return _current;
            }
        }
    }

    /// <inheritdoc />
    public event EventHandler<ForegroundSessionSnapshot>? SnapshotChanged;

    /// <inheritdoc />
    public async Task<Result<ForegroundSessionSnapshot>> StartAsync(DeviceRole role, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (TryGetDisposedError(out var disposedError))
        {
            return Result<ForegroundSessionSnapshot>.Failure(disposedError);
        }

        if (role is not (DeviceRole.Child or DeviceRole.Parent))
        {
            return Result<ForegroundSessionSnapshot>.Failure(
                new Error(ForegroundSessionErrorCodes.InvalidRole, HostString(ForegroundStringKeys.HostInvalidRole)));
        }

        if (!_activityVisibility.IsVisible)
        {
            return Result<ForegroundSessionSnapshot>.Failure(new Error(
                ForegroundSessionErrorCodes.BackgroundStartDenied,
                HostString(ForegroundStringKeys.HostBackgroundStartDenied)));
        }

        var permission = await _notificationPermission.EnsureGrantedAsync(cancellationToken);
        if (!permission.IsSuccess)
        {
            return Result<ForegroundSessionSnapshot>.Failure(permission.Error!);
        }

        if (role is DeviceRole.Child)
        {
            // Android 14+ требует RECORD_AUDIO для FGS-типа microphone; Parent сюда не попадает.
            var microphone = await _microphonePermission.EnsureGrantedAsync(cancellationToken);
            if (!microphone.IsSuccess)
            {
                return Result<ForegroundSessionSnapshot>.Failure(microphone.Error!);
            }
        }

        // Media-сеанс использует локальную сеть (discovery/signaling): на Android 16+ нужно
        // ACCESS_LOCAL_NETWORK. Запрос выполняет Activity, здесь проверяется выдача.
        var localNetwork = await _localNetworkPermission.EnsureGrantedAsync(cancellationToken);
        if (!localNetwork.IsSuccess)
        {
            return Result<ForegroundSessionSnapshot>.Failure(localNetwork.Error!);
        }

        var bound = await EnsureBoundAsync(cancellationToken);
        if (!bound.IsSuccess)
        {
            return Result<ForegroundSessionSnapshot>.Failure(bound.Error!);
        }

        var service = bound.Value;
        var existing = service.Snapshot;
        if (existing is not null && !existing.IsTerminal)
        {
            return existing.Role == role
                ? Result<ForegroundSessionSnapshot>.Success(existing)
                : Result<ForegroundSessionSnapshot>.Failure(new Error(
                    ForegroundSessionErrorCodes.AlreadyRunning,
                    HostString(ForegroundStringKeys.HostAlreadyRunning)));
        }

        var completion = new TaskCompletionSource<Result<ForegroundSessionSnapshot>>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnSnapshot(object? sender, ForegroundSessionSnapshot snapshot)
        {
            if (snapshot.Role != role)
            {
                return;
            }

            if (snapshot.State is MonitoringForegroundState.Running)
            {
                completion.TrySetResult(Result<ForegroundSessionSnapshot>.Success(snapshot));
            }
            else if (snapshot.State is MonitoringForegroundState.Failed && snapshot.Error is not null)
            {
                completion.TrySetResult(Result<ForegroundSessionSnapshot>.Failure(snapshot.Error));
            }
        }

        service.SnapshotChanged += OnSnapshot;
        try
        {
            // Permission-диалог мог поставить Activity на паузу; повторно проверяем видимость.
            if (!_activityVisibility.IsVisible)
            {
                return Result<ForegroundSessionSnapshot>.Failure(new Error(
                    ForegroundSessionErrorCodes.BackgroundStartDenied,
                    HostString(ForegroundStringKeys.HostBackgroundStartDenied)));
            }

            var intent = new Intent(_context, typeof(MonitoringForegroundService))
                .SetAction(MonitoringForegroundService.ActionStart)
                .PutExtra(MonitoringForegroundService.ExtraRole, role.ToString());

            if (OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                _context.StartForegroundService(intent);
            }
            else
            {
                _context.StartService(intent);
            }

            return await completion.Task.WaitAsync(TimeSpan.FromSeconds(StartTimeoutSeconds), cancellationToken);
        }
        catch (TimeoutException)
        {
            Log.Warn(LogTag, "Foreground service did not confirm start in time.");
            return Result<ForegroundSessionSnapshot>.Failure(new Error(
                ForegroundSessionErrorCodes.ServiceUnavailable,
                HostString(ForegroundStringKeys.HostStartUnconfirmed)));
        }
        catch (ForegroundServiceStartNotAllowedException exception)
        {
            Log.Warn(LogTag, "Foreground service start not allowed: " + exception.GetType().Name);
            return Result<ForegroundSessionSnapshot>.Failure(new Error(
                ForegroundSessionErrorCodes.BackgroundStartDenied,
                HostString(ForegroundStringKeys.HostStartNotAllowed)));
        }
        catch (Exception exception) when (exception is not System.OperationCanceledException)
        {
            Log.Warn(LogTag, "Foreground service start failed: " + exception.GetType().Name);
            return Result<ForegroundSessionSnapshot>.Failure(new Error(
                ForegroundSessionErrorCodes.ServiceUnavailable,
                HostString(ForegroundStringKeys.HostStartFailed)));
        }
        finally
        {
            service.SnapshotChanged -= OnSnapshot;
        }
    }

    /// <inheritdoc />
    public async Task<Result<ForegroundSessionSnapshot>> StopAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (TryGetDisposedError(out var disposedError))
        {
            return Result<ForegroundSessionSnapshot>.Failure(disposedError);
        }

        var bound = await EnsureBoundAsync(cancellationToken);
        if (!bound.IsSuccess)
        {
            return Result<ForegroundSessionSnapshot>.Failure(bound.Error!);
        }

        var service = bound.Value;
        var existing = service.Snapshot;
        if (existing is null || existing.IsTerminal)
        {
            return Result<ForegroundSessionSnapshot>.Failure(new Error(
                ForegroundSessionErrorCodes.NotRunning,
                HostString(ForegroundStringKeys.HostNotRunning)));
        }

        var completion = new TaskCompletionSource<Result<ForegroundSessionSnapshot>>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnSnapshot(object? sender, ForegroundSessionSnapshot snapshot)
        {
            if (snapshot.Role == existing.Role && snapshot.State is MonitoringForegroundState.Stopped)
            {
                completion.TrySetResult(Result<ForegroundSessionSnapshot>.Success(snapshot));
            }
        }

        service.SnapshotChanged += OnSnapshot;
        try
        {
            var intent = new Intent(_context, typeof(MonitoringForegroundService))
                .SetAction(MonitoringForegroundService.ActionStop);
            _context.StartService(intent);
            return await completion.Task.WaitAsync(StopTimeout, cancellationToken);
        }
        catch (TimeoutException)
        {
            Log.Warn(LogTag, "Foreground service did not confirm stop in time.");
            return Result<ForegroundSessionSnapshot>.Failure(new Error(
                ForegroundSessionErrorCodes.ServiceUnavailable,
                HostString(ForegroundStringKeys.HostStopUnconfirmed)));
        }
        catch (Exception exception) when (exception is not System.OperationCanceledException)
        {
            Log.Warn(LogTag, "Foreground service stop failed: " + exception.GetType().Name);
            return Result<ForegroundSessionSnapshot>.Failure(new Error(
                ForegroundSessionErrorCodes.ServiceUnavailable,
                HostString(ForegroundStringKeys.HostStopFailed)));
        }
        finally
        {
            service.SnapshotChanged -= OnSnapshot;
        }
    }

    /// <inheritdoc />
    public async Task<Result<ForegroundSessionSnapshot>> GetSnapshotAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (TryGetDisposedError(out var disposedError))
        {
            return Result<ForegroundSessionSnapshot>.Failure(disposedError);
        }

        var bound = await EnsureBoundAsync(cancellationToken);
        if (!bound.IsSuccess)
        {
            return Result<ForegroundSessionSnapshot>.Failure(bound.Error!);
        }

        var snapshot = bound.Value.Snapshot;
        return snapshot is null
            ? Result<ForegroundSessionSnapshot>.Failure(new Error(
                ForegroundSessionErrorCodes.NotRunning,
                HostString(ForegroundStringKeys.HostNotRunning)))
            : Result<ForegroundSessionSnapshot>.Success(snapshot);
    }

    /// <inheritdoc />
    public async Task<Application.Results.Result> AcknowledgeParentAlarmAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (TryGetDisposedError(out var disposedError))
        {
            return Application.Results.Result.Failure(disposedError);
        }

        // Команду подтверждения передаём через привязанный сервис (тот же маршрут, что
        // GetSnapshotAsync/StopAsync), а не StartService: на Android 8+ запуск сервиса из фона
        // может быть запрещён (BackgroundStartNotAllowed), а привязка уже атомарна с получением
        // экземпляра сервиса. Снимок и публикация подтверждения остаются у сервиса.
        var bound = await EnsureBoundAsync(cancellationToken);
        if (!bound.IsSuccess)
        {
            return Application.Results.Result.Failure(bound.Error!);
        }

        try
        {
            bound.Value.AcknowledgeParentAlarm();
            return Application.Results.Result.Success();
        }
        catch (Exception exception) when (exception is not System.OperationCanceledException)
        {
            Log.Warn(LogTag, "Foreground service acknowledge failed: " + exception.GetType().Name);
            return Application.Results.Result.Failure(new Error(
                ForegroundSessionErrorCodes.ServiceUnavailable,
                HostString(ForegroundStringKeys.HostAcknowledgeFailed)));
        }
    }

    /// <summary>Отвязывается от service; дальнейшие Start/Stop недоступны.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        MonitoringForegroundService? service;
        TaskCompletionSource<Result<MonitoringForegroundService>>? pending;
        lock (_sync)
        {
            service = _service;
            _service = null;
            pending = _bindCompletion;
            _bindCompletion = null;
            if (service is not null)
            {
                service.SnapshotChanged -= OnServiceSnapshotChanged;
            }
        }

        // P06: висящий EnsureBoundAsync должен получить disposed-ошибку, а не ложный таймаут.
        pending?.TrySetResult(Result<MonitoringForegroundService>.Failure(CreateDisposedError()));

        try
        {
            _context.UnbindService(_connection);
        }
        catch (Exception exception)
        {
            Log.Warn(LogTag, "UnbindService failed: " + exception.GetType().Name);
        }
    }

    private bool TryGetDisposedError([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Error? error)
    {
        error = Volatile.Read(ref _disposed) == 1 ? CreateDisposedError() : null;
        return error is not null;
    }

    private Error CreateDisposedError() =>
        new(
            ForegroundSessionErrorCodes.ServiceUnavailable,
            HostString(ForegroundStringKeys.HostDisposed));

    /// <summary>
    /// Резолвит строку сообщения хоста из <c>strings.xml</c> по имени из
    /// <see cref="ForegroundStringKeys"/>. Сообщения показываются пользователю через
    /// <c>UserErrorFormatter</c>, поэтому обязательны: отсутствие ресурса — ошибка сборки
    /// ресурсов, а не тихая заглушка.
    /// </summary>
    private string HostString(string resourceName) =>
        AndroidStringResources.GetRequired(_context, resourceName);

    private async Task<Result<MonitoringForegroundService>> EnsureBoundAsync(CancellationToken cancellationToken)
    {
        TaskCompletionSource<Result<MonitoringForegroundService>> completion;
        lock (_sync)
        {
            // После Dispose host не должен снова привязываться к service (иначе появляется
            // bind без владельца, который уже некому отвязать).
            if (Volatile.Read(ref _disposed) == 1)
            {
                return Result<MonitoringForegroundService>.Failure(CreateDisposedError());
            }

            if (_service is not null)
            {
                return Result<MonitoringForegroundService>.Success(_service);
            }

            if (_bindCompletion is not null)
            {
                completion = _bindCompletion;
            }
            else
            {
                completion = new TaskCompletionSource<Result<MonitoringForegroundService>>(TaskCreationOptions.RunContinuationsAsynchronously);
                _bindCompletion = completion;
                var intent = new Intent(_context, typeof(MonitoringForegroundService));
                bool bound;
                try
                {
                    bound = _context.BindService(intent, _connection, Bind.AutoCreate);
                }
                catch (Exception exception)
                {
                    Log.Warn(LogTag, "BindService failed: " + exception.GetType().Name);
                    _bindCompletion = null;
                    var bindFailed = new Error(
                        ForegroundSessionErrorCodes.ServiceUnavailable,
                        HostString(ForegroundStringKeys.HostBindFailed));
                    completion.TrySetResult(Result<MonitoringForegroundService>.Failure(bindFailed));
                    return Result<MonitoringForegroundService>.Failure(bindFailed);
                }

                if (!bound)
                {
                    _bindCompletion = null;
                    var bindRejected = new Error(
                        ForegroundSessionErrorCodes.ServiceUnavailable,
                        HostString(ForegroundStringKeys.HostBindRejected));
                    completion.TrySetResult(Result<MonitoringForegroundService>.Failure(bindRejected));
                    return Result<MonitoringForegroundService>.Failure(bindRejected);
                }
            }
        }

        try
        {
            var boundResult = await completion.Task.WaitAsync(BindTimeout, cancellationToken);
            return Volatile.Read(ref _disposed) == 1
                ? Result<MonitoringForegroundService>.Failure(CreateDisposedError())
                : boundResult;
        }
        catch (TimeoutException)
        {
            Log.Warn(LogTag, "Foreground service bind timed out.");
            lock (_sync)
            {
                if (ReferenceEquals(_bindCompletion, completion))
                {
                    _bindCompletion = null;
                }
            }

            return Result<MonitoringForegroundService>.Failure(new Error(
                ForegroundSessionErrorCodes.ServiceUnavailable,
                HostString(ForegroundStringKeys.HostBindTimeout)));
        }
    }

    private void OnServiceAttached(MonitoringForegroundService service)
    {
        TaskCompletionSource<Result<MonitoringForegroundService>>? completion;
        bool disposed;
        lock (_sync)
        {
            disposed = Volatile.Read(ref _disposed) == 1;
            completion = _bindCompletion;
            _bindCompletion = null;
            if (!disposed)
            {
                _service = service;
                service.SnapshotChanged += OnServiceSnapshotChanged;
            }
        }

        if (disposed)
        {
            // P06: гонка с Dispose — не подписываемся и не удерживаем сервис, ожидающий bind
            // получает disposed-ошибку; Dispose сам отвязал connection.
            completion?.TrySetResult(Result<MonitoringForegroundService>.Failure(CreateDisposedError()));
            return;
        }

        completion?.TrySetResult(Result<MonitoringForegroundService>.Success(service));
        UpdateCurrent(service.Snapshot);
    }

    private void OnServiceDetached()
    {
        MonitoringForegroundService? service;
        TaskCompletionSource<Result<MonitoringForegroundService>>? pending;
        lock (_sync)
        {
            service = _service;
            _service = null;
            pending = _bindCompletion;
            _bindCompletion = null;
            if (service is not null)
            {
                service.SnapshotChanged -= OnServiceSnapshotChanged;
            }
        }

        // P06: если bind ещё не завершился (NullBinding/BindingDied/неожиданный binder),
        // не заставляем EnsureBoundAsync ждать 5 секунд до ложного host_bind_timeout.
        pending?.TrySetResult(Result<MonitoringForegroundService>.Failure(new Error(
            ForegroundSessionErrorCodes.ServiceUnavailable,
            HostString(ForegroundStringKeys.HostBindFailed))));

        var current = Current;
        if (current is not null && !current.IsTerminal)
        {
            UpdateCurrent(new ForegroundSessionSnapshot(
                current.Role,
                MonitoringForegroundState.Failed,
                new Error(ForegroundSessionErrorCodes.ServiceUnavailable, HostString(ForegroundStringKeys.HostServiceStoppedBySystem))));
        }
    }

    private void OnServiceSnapshotChanged(object? sender, ForegroundSessionSnapshot snapshot) => UpdateCurrent(snapshot);

    private void UpdateCurrent(ForegroundSessionSnapshot? snapshot)
    {
        lock (_sync)
        {
            _current = snapshot;
        }

        if (snapshot is not null)
        {
            SnapshotChanged?.Invoke(this, snapshot);
        }
    }

    private sealed class ServiceConnection : Java.Lang.Object, IServiceConnection
    {
        private readonly AndroidForegroundSessionHost _owner;

        public ServiceConnection(AndroidForegroundSessionHost owner) => _owner = owner;

        public void OnServiceConnected(ComponentName? name, IBinder? service)
        {
            if (service is MonitoringForegroundService.LocalBinder binder)
            {
                _owner.OnServiceAttached(binder.Service);
            }
            else
            {
                Log.Warn(LogTag, "Foreground service returned unexpected binder.");
                _owner.OnServiceDetached();
            }
        }

        public void OnServiceDisconnected(ComponentName? name) => _owner.OnServiceDetached();

        public void OnBindingDied(ComponentName? name) => _owner.OnServiceDetached();

        public void OnNullBinding(ComponentName? name) => _owner.OnServiceDetached();
    }
}
