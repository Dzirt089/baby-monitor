using Android.App;
using Android.Content;
using Android.OS;
using Android.Provider;
using Android.Util;
using Android.Views;
using Android.Widget;
using BabyMonitor.App.Composition;
using BabyMonitor.App.Presentation;
using BabyMonitor.Application.Abstractions.Audio;
using BabyMonitor.Application.Abstractions.Discovery;
using BabyMonitor.Application.Abstractions.Monitoring;
using BabyMonitor.Application.Media;
using BabyMonitor.Application.Monitoring;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Platform.Android.ForegroundServices;
using BabyMonitor.Platform.Android.Notifications;
using AndroidUri = Android.Net.Uri;

namespace BabyMonitor.App;

/// <summary>
/// Экран мониторинга: start/stop foreground-сессии через Application-модель, состояние и typed
/// ошибки. Activity только связывает View и команды; строки — в resources.
/// </summary>
[Activity(Label = "@string/monitoring_label", Exported = false)]
public sealed class MonitoringActivity : PermissionActivity
{
    /// <summary>Intent extra с ролью (Child/Parent).</summary>
    public const string ExtraRole = MonitoringIntentKeys.Role;

    private const string UiPreferencesName = "babymonitor_ui";
    private const string KeepScreenOnKey = "keep_screen_on";

    private readonly EventHandler _modelChangedHandler;
    private readonly CancellationTokenSource _lifetime = new();
    private AndroidForegroundSessionHost? _host;
    private MonitoringScreenModel? _model;
    private Task? _initialization;
    private TextView? _status;
    private TextView? _diagnostics;
    private TextView? _error;
    private TextView? _notice;
    private Button? _permissionSettings;
    private ProgressBar? _progress;
    private View? _audioLevelSection;
    private TextView? _audioLevelLabel;
    private ProgressBar? _audioLevel;
    private Button? _start;
    private Button? _stop;
    private Button? _acknowledgeAlarm;
    private AlertDialog? _stopDialog;
    private TextView? _batteryStatus;
    private View? _dndCard;
    private TextView? _dndStatus;
    private Button? _dndSettings;
    private View? _fullScreenCard;
    private TextView? _fullScreenStatus;
    private Button? _fullScreenSettings;
    private AndroidNotificationPolicyAccess? _notificationPolicyAccess;
    private CheckBox? _keepScreenOn;
    private DeviceRole _role;
    private string? _lastStatusText;
    private string? _lastDiagnosticsText;
    private string? _lastErrorText;
    private string? _lastNoticeText;
    private string? _lastAudioLevelLabelText;
    private int _lastAudioLevelPercent = -1;

    /// <summary>Создаёт Activity.</summary>
    public MonitoringActivity()
    {
        _modelChangedHandler = (_, _) => RunOnUiThread(Render);
    }

    /// <inheritdoc />
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        var roleText = Intent?.GetStringExtra(ExtraRole);
        _role = roleText switch
        {
            nameof(DeviceRole.Child) => DeviceRole.Child,
            nameof(DeviceRole.Parent) => DeviceRole.Parent,
            _ => DeviceRole.Unknown
        };
        if (_role is DeviceRole.Unknown)
        {
            Finish();
            return;
        }

        SetContentView(Resource.Layout.activity_monitoring);
        EdgeToEdgeInsets.Apply(this);
        Title = GetString(_role is DeviceRole.Child
            ? Resource.String.monitoring_title_child
            : Resource.String.monitoring_title_parent);
        ActionBar?.SetDisplayHomeAsUpEnabled(true);
        ActionBar?.SetHomeActionContentDescription(Resource.String.cd_monitoring_back);

        _status = FindViewById<TextView>(Resource.Id.monitoring_status);
        _diagnostics = FindViewById<TextView>(Resource.Id.monitoring_diagnostics_text);
        _error = FindViewById<TextView>(Resource.Id.monitoring_error);
        _notice = FindViewById<TextView>(Resource.Id.monitoring_notice);
        _permissionSettings = FindViewById<Button>(Resource.Id.monitoring_permission_settings);
        _progress = FindViewById<ProgressBar>(Resource.Id.monitoring_progress);
        _audioLevelSection = FindViewById<View>(Resource.Id.monitoring_audio_level_section);
        _audioLevelLabel = FindViewById<TextView>(Resource.Id.monitoring_audio_level_label);
        _audioLevel = FindViewById<ProgressBar>(Resource.Id.monitoring_audio_level);
        _start = FindViewById<Button>(Resource.Id.monitoring_start);
        _stop = FindViewById<Button>(Resource.Id.monitoring_stop);
        _acknowledgeAlarm = FindViewById<Button>(Resource.Id.monitoring_acknowledge_alarm);
        _batteryStatus = FindViewById<TextView>(Resource.Id.monitoring_battery_status);
        _dndCard = FindViewById<View>(Resource.Id.monitoring_dnd_card);
        _dndStatus = FindViewById<TextView>(Resource.Id.monitoring_dnd_status);
        _dndSettings = FindViewById<Button>(Resource.Id.monitoring_dnd_settings);
        _fullScreenCard = FindViewById<View>(Resource.Id.monitoring_full_screen_card);
        _fullScreenStatus = FindViewById<TextView>(Resource.Id.monitoring_full_screen_status);
        _fullScreenSettings = FindViewById<Button>(Resource.Id.monitoring_full_screen_settings);
        _notificationPolicyAccess = new AndroidNotificationPolicyAccess(this);
        _keepScreenOn = FindViewById<CheckBox>(Resource.Id.monitoring_keep_screen_on);

        var composition = MonitoringComposition.Create(this, _role);
        _host = composition.Host;
        _model = composition.Model;
        _model.Changed += _modelChangedHandler;

        _start!.Click += async (_, _) => await ExecuteAsync(model => model.StartAsync(_lifetime.Token));
        _stop!.Click += (_, _) => ShowStopConfirmation();
        _start.Enabled = false;
        _stop.Enabled = false;
        if (_acknowledgeAlarm is not null)
        {
            _acknowledgeAlarm.Click += async (_, _) => await ExecuteAsync(model => model.AcknowledgeParentAlarmAsync(_lifetime.Token));
        }
        FindViewById<Button>(Resource.Id.monitoring_diagnostics)!.Click += (_, _) => OpenDiagnostics();
        FindViewById<Button>(Resource.Id.monitoring_battery_settings)!.Click += (_, _) => OpenBatterySettings();
        if (_dndSettings is not null)
        {
            _dndSettings.Click += (_, _) => OpenDndSettings();
        }
        if (_fullScreenSettings is not null)
        {
            _fullScreenSettings.Click += (_, _) => OpenFullScreenSettings();
        }
        var keepScreenOn = _keepScreenOn;
        if (keepScreenOn is not null)
        {
            keepScreenOn.Checked = ReadKeepScreenOnPreference();
            keepScreenOn.CheckedChange += OnKeepScreenOnCheckedChanged;
        }

        if (_permissionSettings is not null)
        {
            _permissionSettings.Click += (_, _) => OpenApplicationSettings();
        }

        ApplyKeepScreenOn();
        RenderBatteryStatus();
        RenderDndStatus();
        RenderFullScreenStatus();
        Render();
        _initialization = InitializeAsync();
    }

    /// <inheritdoc />
    protected override void OnResume()
    {
        base.OnResume();
        var keepScreenOn = _keepScreenOn;
        if (keepScreenOn is not null)
        {
            var enabled = ReadKeepScreenOnPreference();
            if (keepScreenOn.Checked != enabled)
            {
                keepScreenOn.Checked = enabled;
            }
        }

        ApplyKeepScreenOn();
        RenderBatteryStatus();
        RenderDndStatus();
        RenderFullScreenStatus();
    }

    /// <inheritdoc />
    public override bool OnOptionsItemSelected(IMenuItem item)
    {
        if (item.ItemId == Android.Resource.Id.Home)
        {
            Finish();
            return true;
        }

        return base.OnOptionsItemSelected(item);
    }

    /// <inheritdoc />
    protected override void OnDestroy()
    {
        _lifetime.Cancel();
        _stopDialog?.Dismiss();
        _stopDialog = null;
        if (_model is not null)
        {
            _model.Changed -= _modelChangedHandler;
            _model.Dispose();
        }

        _host?.Dispose();
        _host = null;
        _lifetime.Dispose();
        base.OnDestroy();
    }

    private void OnKeepScreenOnCheckedChanged(object? sender, CompoundButton.CheckedChangeEventArgs args)
    {
        WriteKeepScreenOnPreference(args.IsChecked);
        ApplyKeepScreenOn();
    }

    private bool ReadKeepScreenOnPreference()
    {
        var preferences = GetSharedPreferences(UiPreferencesName, FileCreationMode.Private);
        return preferences?.GetBoolean(KeepScreenOnKey, false) ?? false;
    }

    private void WriteKeepScreenOnPreference(bool enabled)
    {
        var editor = GetSharedPreferences(UiPreferencesName, FileCreationMode.Private)?.Edit();
        if (editor is null)
        {
            return;
        }

        editor.PutBoolean(KeepScreenOnKey, enabled);
        editor.Apply();
    }

    /// <summary>
    /// Флаг окна привязан к Activity, а не к View: при пересоздании (поворот/тема) его нужно
    /// выставить заново из сохранённой настройки в OnCreate и OnResume.
    /// </summary>
    private void ApplyKeepScreenOn()
    {
        Window?.SetFlags(
            WindowManagerFlags.KeepScreenOn,
            ReadKeepScreenOnPreference() ? WindowManagerFlags.KeepScreenOn : 0);
    }

    /// <summary>
    /// Фактический статус исключения оптимизации батареи, а не только текст-инструкция:
    /// перепроверяется в OnResume после возврата из системных настроек.
    /// </summary>
    private void RenderBatteryStatus()
    {
        if (_batteryStatus is null)
        {
            return;
        }

        var powerManager = (PowerManager?)GetSystemService(PowerService);
        var packageName = PackageName;
        if (powerManager is null || string.IsNullOrWhiteSpace(packageName))
        {
            // PackageName пуст или PowerManager недоступен: запрос вернул бы тихий false,
            // поэтому показываем нейтральный текст вместо ложного «разрешите работу в фоне».
            _batteryStatus.Text = GetString(Resource.String.monitoring_battery_status_unknown);
            return;
        }

        var ignoring = powerManager.IsIgnoringBatteryOptimizations(packageName);
        _batteryStatus.Text = GetString(ignoring
            ? Resource.String.monitoring_battery_status_ignoring
            : Resource.String.monitoring_battery_status_restricted);
    }

    /// <summary>
    /// Карточка DND только для Parent: показывает, выдан ли доступ к политике уведомлений,
    /// и перепроверяется в OnResume после возврата из системных настроек (F18/D6).
    /// </summary>
    private void RenderDndStatus()
    {
        if (_dndCard is null)
        {
            return;
        }

        var showDnd = _role is DeviceRole.Parent;
        _dndCard.Visibility = showDnd ? ViewStates.Visible : ViewStates.Gone;
        if (!showDnd || _dndStatus is null)
        {
            return;
        }

        var granted = _notificationPolicyAccess?.IsGranted() == true;
        _dndStatus.Text = GetString(granted
            ? Resource.String.monitoring_dnd_status_granted
            : Resource.String.monitoring_dnd_status_not_granted);
    }

    private void OpenDndSettings() => _notificationPolicyAccess?.OpenSettings();

    /// <summary>
    /// Карточка полноэкранной тревоги только для Parent (review I-1): на Android 14+ доступ
    /// USE_FULL_SCREEN_INTENT — special access; статус перепроверяется в OnResume после
    /// возврата из системных настроек.
    /// </summary>
    private void RenderFullScreenStatus()
    {
        if (_fullScreenCard is null)
        {
            return;
        }

        var showFullScreen = _role is DeviceRole.Parent;
        _fullScreenCard.Visibility = showFullScreen ? ViewStates.Visible : ViewStates.Gone;
        if (!showFullScreen || _fullScreenStatus is null)
        {
            return;
        }

        var granted = _notificationPolicyAccess?.CanUseFullScreenIntent() == true;
        _fullScreenStatus.Text = GetString(granted
            ? Resource.String.monitoring_full_screen_status_granted
            : Resource.String.monitoring_full_screen_status_not_granted);
    }

    private void OpenFullScreenSettings() => _notificationPolicyAccess?.OpenFullScreenIntentSettings();

    private async Task InitializeAsync()
    {
        try
        {
            if (_model is not null)
            {
                await _model.InitializeAsync(_lifetime.Token);
            }
        }
        catch (System.OperationCanceledException exception)
        {
            // Отмена при уходе с экрана — штатное завершение, не ошибка UI-потока.
            Log.Warn(nameof(MonitoringActivity), "Monitoring operation canceled: " + exception.GetType().Name);
        }
        catch (Exception exception) when (exception is not System.OperationCanceledException)
        {
            Log.Warn(nameof(MonitoringActivity), "Monitoring operation failed: " + exception.GetType().Name);
            RunOnUiThread(Render);
        }
        finally
        {
            RunOnUiThread(Render);
        }
    }

    /// <summary>
    /// Случайный тап ночью не должен обрывать мониторинг: Stop спрашивает подтверждение.
    /// Повторное нажатие при уже открытом диалоге новый диалог не создаёт.
    /// </summary>
    private void ShowStopConfirmation()
    {
        if (_model is null
            || !_model.IsInitialized
            || _model.IsBusy
            || _initialization is { IsCompleted: false }
            || _stopDialog is { IsShowing: true })
        {
            return;
        }

        var builder = new AlertDialog.Builder(this);
        builder.SetTitle(Resource.String.monitoring_stop_confirm_title);
        builder.SetMessage(Resource.String.monitoring_stop_confirm_message);
        builder.SetPositiveButton(Resource.String.monitoring_stop_confirm_positive, (_, _) =>
        {
            _stopDialog = null;
            // ExecuteAsync наблюдает и логирует исключения (OperationCanceledException и прочие),
            // поэтому вызов диалога остаётся fire-and-forget без unobserved исключений.
            _ = ExecuteAsync(model => model.StopAsync(_lifetime.Token));
        });
        builder.SetNegativeButton(Resource.String.monitoring_stop_confirm_negative, (_, _) => { });
        var dialog = builder.Create();
        _stopDialog = dialog;
        dialog?.Show();
    }

    private async Task ExecuteAsync(Func<MonitoringScreenModel, Task> action)
    {
        if (_model is null || !_model.IsInitialized || _initialization is { IsCompleted: false })
        {
            return;
        }

        try
        {
            await action(_model);
        }
        catch (System.OperationCanceledException exception)
        {
            // Отмена Start/Stop при уходе с экрана — штатное завершение.
            Log.Warn(nameof(MonitoringActivity), "Monitoring operation canceled: " + exception.GetType().Name);
        }
        catch (Exception exception) when (exception is not System.OperationCanceledException)
        {
            Log.Warn(nameof(MonitoringActivity), "Monitoring operation failed: " + exception.GetType().Name);
            RunOnUiThread(Render);
        }
        finally
        {
            RunOnUiThread(Render);
        }
    }

    private void OpenDiagnostics()
    {
        var intent = new Intent(this, typeof(DiagnosticsActivity));
        intent.PutExtra(DiagnosticsActivity.ExtraRole, _role.ToString());
        StartActivity(intent);
    }

    /// <summary>
    /// Ведёт на системный экран отключения оптимизации батареи. Экран есть не у всех OEM:
    /// сначала пробуем общий настройки оптимизации, затем карточку приложения, иначе Toast.
    /// Открытие настроек — вспомогательное действие и не должно ронять экран мониторинга.
    /// </summary>
    private void OpenBatterySettings()
    {
        if (TryStartSettings(new Intent(Settings.ActionIgnoreBatteryOptimizationSettings)))
        {
            return;
        }

        if (TryOpenApplicationSettings())
        {
            return;
        }

        ShowSettingsUnavailable();
    }

    private void OpenApplicationSettings()
    {
        if (!TryOpenApplicationSettings())
        {
            ShowSettingsUnavailable();
        }
    }

    private bool TryOpenApplicationSettings() =>
        TryStartSettings(new Intent(
            Settings.ActionApplicationDetailsSettings,
            AndroidUri.Parse("package:" + PackageName)));

    private bool TryStartSettings(Intent intent)
    {
        intent.AddFlags(ActivityFlags.NewTask);
        try
        {
            StartActivity(intent);
            return true;
        }
        catch (ActivityNotFoundException exception)
        {
            // На части прошивок экрана нет: переходим к следующему уровню fallback, а не падаем.
            Log.Warn(nameof(MonitoringActivity), "Settings screen unavailable: " + exception.GetType().Name);
            return false;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Log.Warn(nameof(MonitoringActivity), "Settings screen failed: " + exception.GetType().Name);
            return false;
        }
    }

    private void ShowSettingsUnavailable() =>
        Toast.MakeText(this, Resource.String.monitoring_settings_unavailable, ToastLength.Long)?.Show();

    private static int MapForegroundState(MonitoringForegroundState? state) => state switch
    {
        MonitoringForegroundState.Starting => Resource.String.monitoring_state_starting,
        MonitoringForegroundState.Running => Resource.String.monitoring_state_running,
        MonitoringForegroundState.Stopping => Resource.String.monitoring_state_stopping,
        MonitoringForegroundState.Stopped => Resource.String.monitoring_state_stopped,
        MonitoringForegroundState.Failed => Resource.String.monitoring_state_failed,
        _ => Resource.String.monitoring_state_initial
    };

    /// <summary>
    /// Отказ в разрешении оставляет только путь через системные настройки: прячем кнопку,
    /// пока ошибки нет или она не про права, чтобы не отправлять пользователя в настройки зря.
    /// </summary>
    private static bool IsPermissionError(string? errorCode) => errorCode is
        ForegroundSessionErrorCodes.MicrophonePermissionDenied
        or ForegroundSessionErrorCodes.NotificationPermissionDenied
        or AudioErrorCodes.CapturePermissionDenied
        or DiscoveryErrorCodes.PermissionDenied;

    private void Render()
    {
        if (_model is null)
        {
            return;
        }

        var snapshot = _model.Snapshot;
        var state = snapshot?.State;
        var media = snapshot?.Media;
        var showUnacknowledgedAlarm = _model.Role is DeviceRole.Parent
            && media is { ParentAlarmActive: true }
            && snapshot?.ParentAlarmAcknowledged != true;
        if (_status is not null)
        {
            _status.AccessibilityLiveRegion = showUnacknowledgedAlarm
                ? AccessibilityLiveRegion.Assertive
                : AccessibilityLiveRegion.Polite;
            var statusText = showUnacknowledgedAlarm
                ? GetString(Resource.String.monitoring_state_parent_alarm)
                : media is null
                ? GetString(MapForegroundState(state))
                : GetString(media.State switch
                {
                    MediaSessionState.MediaFlowing => Resource.String.monitoring_state_media_flowing,
                    MediaSessionState.Degraded => Resource.String.monitoring_state_media_degraded,
                    MediaSessionState.Reconnecting => Resource.String.monitoring_state_reconnecting,
                    MediaSessionState.Stopping => Resource.String.monitoring_state_stopping,
                    MediaSessionState.Stopped => Resource.String.monitoring_state_stopped,
                    MediaSessionState.Failed => Resource.String.monitoring_state_failed,
                    MediaSessionState.Idle => Resource.String.monitoring_state_initial,
                    _ => Resource.String.monitoring_state_connecting
                });
            SetTextIfChanged(_status, statusText, ref _lastStatusText);
        }

        if (_diagnostics is not null)
        {
            var roleText = GetString(_model.Role is DeviceRole.Child
                ? Resource.String.monitoring_role_child
                : Resource.String.monitoring_role_parent);
            var stateText = GetString(MapForegroundState(state));
            var mediaText = media is null
                ? GetString(Resource.String.monitoring_media_state_idle)
                : GetString(MediaStateLabels.ToResourceId(media.State));
            var diagnosticsText = string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                GetString(Resource.String.monitoring_diagnostics_format),
                roleText,
                stateText,
                mediaText);
            SetTextIfChanged(_diagnostics, diagnosticsText, ref _lastDiagnosticsText);
        }

        if (_error is not null)
        {
            var hasError = !string.IsNullOrWhiteSpace(_model.ErrorCode);
            _error.Visibility = hasError ? ViewStates.Visible : ViewStates.Gone;
            if (hasError)
            {
                var errorText = UserErrorFormatter.ForUser(
                    _model.ErrorCode,
                    _model.ErrorMessage,
                    GetString(Resource.String.monitoring_unexpected_error));
                SetTextIfChanged(_error, errorText, ref _lastErrorText);
            }
        }

        if (_notice is not null)
        {
            _notice.Visibility = _model.IsRoleMismatch ? ViewStates.Visible : ViewStates.Gone;
            if (_model.IsRoleMismatch)
            {
                SetTextIfChanged(_notice, GetString(Resource.String.monitoring_role_mismatch), ref _lastNoticeText);
            }
        }

        if (_permissionSettings is not null)
        {
            _permissionSettings.Visibility = IsPermissionError(_model.ErrorCode)
                ? ViewStates.Visible
                : ViewStates.Gone;
        }

        if (_progress is not null)
        {
            _progress.Visibility = _model.IsBusy ? ViewStates.Visible : ViewStates.Gone;
        }

        var showAudioLevel = _role is DeviceRole.Parent;
        if (_audioLevelSection is not null)
        {
            _audioLevelSection.Visibility = showAudioLevel ? ViewStates.Visible : ViewStates.Gone;
        }

        if (showAudioLevel)
        {
            var audioLevelPercent = Math.Clamp(media?.AudioLevelPercent ?? 0, 0, 100);
            if (_audioLevel is not null && _lastAudioLevelPercent != audioLevelPercent)
            {
                _lastAudioLevelPercent = audioLevelPercent;
                _audioLevel.Progress = audioLevelPercent;
            }

            if (_audioLevelLabel is not null)
            {
                var audioLevelText = string.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    GetString(Resource.String.monitoring_audio_level_value_format),
                    audioLevelPercent);
                SetTextIfChanged(_audioLevelLabel, audioLevelText, ref _lastAudioLevelLabelText);
            }
        }

        if (_start is not null)
        {
            _start.Enabled = _model.IsInitialized && !_model.IsBusy && !_model.IsRoleMismatch
                && (snapshot is null || snapshot.IsTerminal);
        }

        if (_stop is not null)
        {
            _stop.Enabled = _model.IsInitialized && !_model.IsBusy && snapshot is not null && !snapshot.IsTerminal;
        }

        if (_acknowledgeAlarm is not null)
        {
            _acknowledgeAlarm.Visibility = showUnacknowledgedAlarm ? ViewStates.Visible : ViewStates.Gone;
            _acknowledgeAlarm.Enabled = showUnacknowledgedAlarm && !_model.IsBusy && _model.IsInitialized;
        }
    }

    /// <summary>
    /// Обновляет текст только при изменении: Render вызывается на каждый live-refresh snapshot
    /// (~1 раз/с), и повторный setText даёт лишний layout/churn без пользы для UI.
    /// </summary>
    private static void SetTextIfChanged(TextView view, string text, ref string? cachedText)
    {
        if (string.Equals(cachedText, text, StringComparison.Ordinal))
        {
            return;
        }

        cachedText = text;
        view.Text = text;
    }
}
