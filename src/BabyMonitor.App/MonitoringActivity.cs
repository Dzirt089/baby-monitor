using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Content.Res;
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
[Activity(Label = "@string/monitoring_label", Exported = false, LaunchMode = LaunchMode.SingleTop)]
[IntentFilter([MonitoringIntentKeys.OpenMonitoringAction], Categories = [Intent.CategoryDefault])]
public sealed class MonitoringActivity : PermissionActivity
{
    /// <summary>Intent extra с ролью (Child/Parent).</summary>
    public const string ExtraRole = MonitoringIntentKeys.Role;

    private const string UiPreferencesName = "babymonitor_ui";
    private const string KeepScreenOnKey = "keep_screen_on";
    private const string DimScreenKey = "dim_screen";
    private const string SoundCheckShownKey = "sound_check_shown";
    private const float DimScreenBrightness = 0.15f;
    private const float BrightnessDefault = -1f;
    private const int SensitivityMaxProgress = 4;

    private enum StateBadge
    {
        Calm,
        Loud,
        Cry
    }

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
    private TextView? _stateBadge;
    private StateBadge? _renderedStateBadge;
    private TextView? _childIndicator;
    private ProgressBar? _audioLevel;
    private LevelRingView? _audioLevelRing;
    private View? _sensitivitySection;
    private SeekBar? _sensitivity;
    private TextView? _sensitivityValue;
    private CheckBox? _autoCalibrate;
    private CheckBox? _cryAi;
    private Button? _start;
    private Button? _stop;
    private Button? _acknowledgeAlarm;
    private AlertDialog? _stopDialog;
    private AlertDialog? _soundCheckDialog;
    private TextView? _batteryStatus;
    private View? _dndCard;
    private TextView? _dndStatus;
    private Button? _dndSettings;
    private View? _fullScreenCard;
    private TextView? _fullScreenStatus;
    private Button? _fullScreenSettings;
    private AndroidNotificationPolicyAccess? _notificationPolicyAccess;
    private MonitoringPreflight? _preflight;
    private AlertDialog? _startBlockedDialog;
    private CheckBox? _keepScreenOn;
    private CheckBox? _dimScreen;
    private AudioDetectionSettingsStore? _audioDetectionSettings;
    private DeviceRole _role;
    private string? _lastStatusText;
    private string? _lastDiagnosticsText;
    private string? _lastErrorText;
    private string? _lastNoticeText;
    private string? _lastAudioLevelLabelText;
    private string? _lastChildIndicatorText;
    private string? _lastSensitivityText;
    private int _lastAudioLevelPercent = -1;
    private bool _screenDimmed;
    private float _previousScreenBrightness = BrightnessDefault;
    private bool _soundCheckShownThisScreen;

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
        _stateBadge = FindViewById<TextView>(Resource.Id.monitoring_state_badge);
        _childIndicator = FindViewById<TextView>(Resource.Id.monitoring_child_indicator);
        _audioLevel = FindViewById<ProgressBar>(Resource.Id.monitoring_audio_level);
        _audioLevelRing = FindViewById<LevelRingView>(Resource.Id.monitoring_audio_level_ring);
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
        _dimScreen = FindViewById<CheckBox>(Resource.Id.monitoring_dim_screen);
        _sensitivitySection = FindViewById<View>(Resource.Id.monitoring_sensitivity_section);
        _sensitivity = FindViewById<SeekBar>(Resource.Id.monitoring_sensitivity);
        _sensitivityValue = FindViewById<TextView>(Resource.Id.monitoring_sensitivity_value);
        _autoCalibrate = FindViewById<CheckBox>(Resource.Id.monitoring_auto_calibrate);
        _cryAi = FindViewById<CheckBox>(Resource.Id.monitoring_cry_ai);
        _audioDetectionSettings = (Application as BabyMonitorApplication)?.AudioDetectionSettings;

        var composition = MonitoringComposition.Create(this, _role);
        _host = composition.Host;
        _model = composition.Model;
        _model.Changed += _modelChangedHandler;
        _preflight = new MonitoringPreflight(this);

        _start!.Click += async (_, _) => await ExecuteAsync(StartWithPreflightAsync);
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

        var dimScreen = _dimScreen;
        if (dimScreen is not null)
        {
            dimScreen.Checked = ReadDimScreenPreference();
            dimScreen.CheckedChange += OnDimScreenCheckedChanged;
        }

        RenderAudioSettings();
        var sensitivity = _sensitivity;
        if (sensitivity is not null)
        {
            sensitivity.ProgressChanged += OnSensitivityProgressChanged;
        }

        var autoCalibrate = _autoCalibrate;
        if (autoCalibrate is not null)
        {
            autoCalibrate.CheckedChange += OnAutoCalibrateCheckedChanged;
        }

        var cryAi = _cryAi;
        if (cryAi is not null)
        {
            cryAi.CheckedChange += OnCryAiCheckedChanged;
        }

        if (_permissionSettings is not null)
        {
            _permissionSettings.Click += (_, _) => OpenApplicationSettings();
        }

        ApplyKeepScreenOn();
        ApplyScreenDim();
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

        var dimScreen = _dimScreen;
        if (dimScreen is not null)
        {
            var dimmed = ReadDimScreenPreference();
            if (dimScreen.Checked != dimmed)
            {
                dimScreen.Checked = dimmed;
            }
        }

        ApplyKeepScreenOn();
        ApplyScreenDim();
        RenderBatteryStatus();
        RenderDndStatus();
        RenderAudioSettings();
        RenderFullScreenStatus();
    }

    /// <inheritdoc />
    protected override void OnPause()
    {
        // D7/F23: яркость окна принадлежит Activity — при уходе с экрана возвращаем прежнюю,
        // чтобы ночной режим не влиял на системные экраны и другие приложения.
        RestoreScreenBrightness();
        base.OnPause();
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
        RestoreScreenBrightness();
        _stopDialog?.Dismiss();
        _stopDialog = null;
        _soundCheckDialog?.Dismiss();
        _soundCheckDialog = null;
        _startBlockedDialog?.Dismiss();
        _startBlockedDialog = null;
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

    private void OnDimScreenCheckedChanged(object? sender, CompoundButton.CheckedChangeEventArgs args)
    {
        WriteDimScreenPreference(args.IsChecked);
        ApplyScreenDim();
    }

    private bool ReadDimScreenPreference()
    {
        var preferences = GetSharedPreferences(UiPreferencesName, FileCreationMode.Private);
        return preferences?.GetBoolean(DimScreenKey, false) ?? false;
    }

    private void WriteDimScreenPreference(bool enabled)
    {
        var editor = GetSharedPreferences(UiPreferencesName, FileCreationMode.Private)?.Edit();
        if (editor is null)
        {
            return;
        }

        editor.PutBoolean(DimScreenKey, enabled);
        editor.Apply();
    }

    /// <summary>
    /// D7/F23: ночной режим приглушает экран (ScreenBrightness = 0.15f). Прежняя яркость
    /// запоминается один раз и восстанавливается в <see cref="OnPause"/>/<see cref="OnDestroy"/>,
    /// а при повторном включении после OnResume применяется снова из сохранённой настройки.
    /// </summary>
    private void ApplyScreenDim()
    {
        var window = Window;
        if (window?.Attributes is not { } attributes)
        {
            return;
        }

        if (ReadDimScreenPreference())
        {
            if (!_screenDimmed)
            {
                _previousScreenBrightness = attributes.ScreenBrightness;
                _screenDimmed = true;
            }

            attributes.ScreenBrightness = DimScreenBrightness;
            window.Attributes = attributes;
            return;
        }

        RestoreScreenBrightness();
    }

    private void RestoreScreenBrightness()
    {
        if (!_screenDimmed)
        {
            return;
        }

        _screenDimmed = false;
        var window = Window;
        if (window?.Attributes is not { } attributes)
        {
            return;
        }

        attributes.ScreenBrightness = _previousScreenBrightness;
        window.Attributes = attributes;
        _previousScreenBrightness = BrightnessDefault;
    }

    private void OnSensitivityProgressChanged(object? sender, SeekBar.ProgressChangedEventArgs args)
    {
        if (args.FromUser)
        {
            var preset = (AudioSensitivityPreset)Math.Clamp(args.Progress, 0, SensitivityMaxProgress);
            _audioDetectionSettings?.SetSensitivity(preset);
        }

        RenderSensitivityValue(args.Progress);
    }

    private void OnAutoCalibrateCheckedChanged(object? sender, CompoundButton.CheckedChangeEventArgs args)
    {
        _audioDetectionSettings?.SetAutoCalibrate(args.IsChecked);
    }

    private void OnCryAiCheckedChanged(object? sender, CompoundButton.CheckedChangeEventArgs args)
    {
        _audioDetectionSettings?.SetCryAiEnabled(args.IsChecked);
    }

    /// <summary>
    /// D13/D14: секция «Чувствительность» и чекбоксы ИИ — только для Parent; значения берутся из
    /// общего хранилища настроек (тот же экземпляр получает координатор media-сеанса).
    /// </summary>
    private void RenderAudioSettings()
    {
        var isParent = _role is DeviceRole.Parent;
        if (_sensitivitySection is not null)
        {
            _sensitivitySection.Visibility = isParent ? ViewStates.Visible : ViewStates.Gone;
        }

        if (!isParent)
        {
            return;
        }

        var store = _audioDetectionSettings;
        var sensitivity = _sensitivity;
        if (store is not null && sensitivity is not null)
        {
            var progress = (int)store.Sensitivity;
            if (sensitivity.Progress != progress)
            {
                sensitivity.Progress = progress;
            }
        }

        RenderSensitivityValue(sensitivity?.Progress ?? (int)(store?.Sensitivity ?? AudioSensitivityPreset.Normal));
        if (_autoCalibrate is not null && store is not null && _autoCalibrate.Checked != store.AutoCalibrate)
        {
            _autoCalibrate.Checked = store.AutoCalibrate;
        }

        if (_cryAi is not null && store is not null && _cryAi.Checked != store.CryAiEnabled)
        {
            _cryAi.Checked = store.CryAiEnabled;
        }
    }

    private void RenderSensitivityValue(int progress)
    {
        if (_sensitivityValue is null)
        {
            return;
        }

        var preset = (AudioSensitivityPreset)Math.Clamp(progress, 0, SensitivityMaxProgress);
        var presetLabel = GetString(MapSensitivityLabel(preset));
        var text = string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            GetString(Resource.String.monitoring_sensitivity_value_format),
            presetLabel);
        SetTextIfChanged(_sensitivityValue, text, ref _lastSensitivityText);
    }

    private static int MapSensitivityLabel(AudioSensitivityPreset preset) => preset switch
    {
        AudioSensitivityPreset.VeryLow => Resource.String.monitoring_sensitivity_very_low,
        AudioSensitivityPreset.Low => Resource.String.monitoring_sensitivity_low,
        AudioSensitivityPreset.High => Resource.String.monitoring_sensitivity_high,
        AudioSensitivityPreset.VeryHigh => Resource.String.monitoring_sensitivity_very_high,
        _ => Resource.String.monitoring_sensitivity_normal
    };

    /// <summary>
    /// D9/F34: одноразовая подсказка «Проверьте звук» для Parent после первого перехода сеанса
    /// в «звук передаётся»/Running. Не показывается на Child (текст и одноразовый флаг относятся
    /// к Parent-секции чувствительности, M-1) и после destroy/finishing (I-1). Флаг
    /// <c>sound_check_shown</c> записывается только после успешного <c>AlertDialog.Show()</c>
    /// (M-5), чтобы неудачный показ не терял подсказку навсегда.
    /// </summary>
    private void ShowSoundCheckIfNeeded(ForegroundSessionSnapshot snapshot)
    {
        if (IsFinishing || IsDestroyed)
        {
            return;
        }

        var started = snapshot.Media is { State: MediaSessionState.MediaFlowing };
        if (_role is not DeviceRole.Parent || !started || _soundCheckShownThisScreen)
        {
            return;
        }

        if (_soundCheckDialog is { IsShowing: true })
        {
            return;
        }

        var preferences = GetSharedPreferences(UiPreferencesName, FileCreationMode.Private);
        if (preferences?.GetBoolean(SoundCheckShownKey, false) == true)
        {
            _soundCheckShownThisScreen = true;
            return;
        }

        AlertDialog? dialog;
        try
        {
            var builder = new AlertDialog.Builder(this);
            builder.SetTitle(Resource.String.monitoring_sound_check_title);
            builder.SetMessage(Resource.String.monitoring_sound_check_message);
            builder.SetPositiveButton(Resource.String.monitoring_sound_check_ok, (_, _) => { _soundCheckDialog = null; });
            dialog = builder.Create();
            if (dialog is null)
            {
                return;
            }

            dialog.Show();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // I-1: окно уже недоступно (Activity уничтожена между проверкой и Show, BadTokenException) —
            // не роняем экран и не расходуем одноразовый флаг; подсказка появится при следующем
            // успешном старте.
            Log.Warn(nameof(MonitoringActivity), "Sound check dialog skipped: " + exception.GetType().Name);
            return;
        }

        _soundCheckDialog = dialog;
        _soundCheckShownThisScreen = true;
        var editor = preferences?.Edit();
        if (editor is not null)
        {
            editor.PutBoolean(SoundCheckShownKey, true);
            editor.Apply();
        }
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
        if (_dndSettings is not null)
        {
            _dndSettings.Enabled = !granted;
        }
    }

    private void OpenDndSettings()
    {
        if (_notificationPolicyAccess?.OpenSettings() != true)
        {
            ShowSettingsUnavailable();
        }
    }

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
        if (_fullScreenSettings is not null)
        {
            _fullScreenSettings.Enabled = !granted;
        }
    }

    private void OpenFullScreenSettings()
    {
        if (_notificationPolicyAccess?.OpenFullScreenIntentSettings() != true)
        {
            ShowSettingsUnavailable();
        }
    }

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

    private async Task StartWithPreflightAsync(MonitoringScreenModel model)
    {
        var preflight = _preflight;
        if (preflight is null)
        {
            return;
        }

        var result = await preflight.CheckAsync(_role, _lifetime.Token);
        if (result.Status is not StartPreflightStatus.Ready)
        {
            ShowStartBlocked(result.Status);
            return;
        }

        await model.StartAsync(_lifetime.Token);
    }

    private void ShowStartBlocked(StartPreflightStatus status)
    {
        if (IsFinishing || IsDestroyed)
        {
            return;
        }

        if (status is StartPreflightStatus.StoreFailed)
        {
            Toast.MakeText(this, Resource.String.monitoring_start_store_failed, ToastLength.Long)?.Show();
            return;
        }

        if (_startBlockedDialog is { IsShowing: true })
        {
            return;
        }

        var (messageResource, positiveResource, action) = status switch
        {
            StartPreflightStatus.LanReadFailed => (
                Resource.String.monitoring_start_lan_check_failed,
                Resource.String.monitoring_start_retry,
                StartBlockedAction.Retry),
            StartPreflightStatus.NoLan => (
                Resource.String.monitoring_start_no_wifi,
                Resource.String.monitoring_start_open_wifi_settings,
                StartBlockedAction.OpenWifi),
            StartPreflightStatus.MultipleTrustedPeers => (
                Resource.String.monitoring_start_multiple_peers,
                Resource.String.monitoring_start_open_pairing,
                StartBlockedAction.OpenPairing),
            _ => (
                Resource.String.monitoring_start_requires_pairing,
                Resource.String.monitoring_start_open_pairing,
                StartBlockedAction.OpenPairing)
        };

        var builder = new AlertDialog.Builder(this);
        builder.SetTitle(_role is DeviceRole.Child ? Resource.String.monitoring_title_child : Resource.String.monitoring_title_parent);
        builder.SetMessage(messageResource);
        builder.SetPositiveButton(positiveResource, (_, _) =>
        {
            _startBlockedDialog = null;
            switch (action)
            {
                case StartBlockedAction.OpenWifi:
                    OpenWifiSettings();
                    break;
                case StartBlockedAction.Retry:
                    _ = ExecuteAsync(StartWithPreflightAsync);
                    break;
                default:
                    OpenPairing();
                    break;
            }
        });
        builder.SetNegativeButton(Resource.String.monitoring_start_cancel, (_, _) => { _startBlockedDialog = null; });
        var dialog = builder.Create();
        _startBlockedDialog = dialog;
        dialog?.Show();
    }

    private enum StartBlockedAction
    {
        OpenPairing = 0,
        OpenWifi = 1,
        Retry = 2
    }

    private void OpenPairing()
    {
        var intent = new Intent(this, typeof(PairingActivity));
        intent.PutExtra(PairingActivity.ExtraRole, _role.ToString());
        StartActivity(intent);
    }

    private void OpenWifiSettings()
    {
        if (!TryStartSettings(new Intent(Settings.ActionWifiSettings)))
        {
            ShowSettingsUnavailable();
        }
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
        // I-1: InitializeAsync/ExecuteAsync в finally вызывают RunOnUiThread(Render), который может
        // прийти после OnDestroy/Finish; на уничтоженной Activity нельзя трогать View и показывать
        // диалоги (риск BadTokenException/WindowLeaked).
        if (_model is null || IsFinishing || IsDestroyed)
        {
            return;
        }

        var snapshot = _model.Snapshot;
        if (snapshot is not null && snapshot.Role != _role)
        {
            // Снимок чужой роли не должен смешиваться с этим экраном: показываем только notice
            // о несовпадении роли, а состояние/бейдж/Stop относятся к своей роли.
            snapshot = null;
        }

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

        // D8/F24: индикатор уровня показывается для обеих ролей — Parent видит воспроизводимый
        // звук, Child — локальный уровень захваченного микрофона (без передачи/записи).
        var showAudioLevel = _role is DeviceRole.Child or DeviceRole.Parent;
        if (_audioLevelSection is not null)
        {
            _audioLevelSection.Visibility = showAudioLevel ? ViewStates.Visible : ViewStates.Gone;
        }

        if (showAudioLevel)
        {
            var audioLevelPercent = Math.Clamp(media?.AudioLevelPercent ?? 0, 0, 100);
            if (_audioLevel is not null)
            {
                _audioLevel.Visibility = _role == DeviceRole.Parent ? ViewStates.Visible : ViewStates.Gone;
                if (_lastAudioLevelPercent != audioLevelPercent)
                {
                    _audioLevel.Progress = audioLevelPercent;
                }
            }

            if (_audioLevelRing is not null)
            {
                _audioLevelRing.Visibility = _role == DeviceRole.Child ? ViewStates.Visible : ViewStates.Gone;
                _audioLevelRing.SetLevel(audioLevelPercent);
            }

            if (_lastAudioLevelPercent != audioLevelPercent)
            {
                _lastAudioLevelPercent = audioLevelPercent;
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

        RenderStateBadge(media);
        RenderChildIndicator(media);

        if (_start is not null)
        {
            _start.Enabled = _model.IsInitialized && !_model.IsBusy && !_model.IsRoleMismatch
                && (snapshot is null || snapshot.IsTerminal);
        }

        if (_stop is not null)
        {
            _stop.Enabled = _model.IsInitialized && !_model.IsBusy && !_model.IsRoleMismatch
                && snapshot is not null && !snapshot.IsTerminal;
        }

        if (_acknowledgeAlarm is not null)
        {
            _acknowledgeAlarm.Visibility = showUnacknowledgedAlarm ? ViewStates.Visible : ViewStates.Gone;
            _acknowledgeAlarm.Enabled = showUnacknowledgedAlarm && !_model.IsBusy && _model.IsInitialized;
        }

        if (snapshot is not null)
        {
            ShowSoundCheckIfNeeded(snapshot);
        }
    }

    /// <summary>
    /// Бейдж состояния Parent «Тихо / Громкий звук / Плач» в карточке уровня звука: видим только
    /// роли Parent при активной media-сессии; источник — подтверждённый ИИ плач, иначе attention,
    /// иначе тишина. Текст и цвета обновляются только при смене состояния, без аллокаций на
    /// каждый Render.
    /// </summary>
    private void RenderStateBadge(MediaSessionSnapshot? media)
    {
        if (_stateBadge is null)
        {
            return;
        }

        if (_role is not DeviceRole.Parent
            || media is null
            || media.State is not MediaSessionState.MediaFlowing)
        {
            _stateBadge.Visibility = ViewStates.Gone;
            _renderedStateBadge = null;
            return;
        }

        _stateBadge.Visibility = ViewStates.Visible;
        var state = media.CryAiDiagnostics?.CryConfirmed == true
            ? StateBadge.Cry
            : media.AttentionActive
                ? StateBadge.Loud
                : StateBadge.Calm;
        if (_renderedStateBadge == state)
        {
            return;
        }

        _renderedStateBadge = state;
        var (textResource, backgroundResource, textColorResource) = state switch
        {
            StateBadge.Cry => (
                Resource.String.monitoring_state_cry,
                Resource.Color.monitoring_state_cry_bg,
                Resource.Color.monitoring_state_cry_text),
            StateBadge.Loud => (
                Resource.String.monitoring_state_loud,
                Resource.Color.monitoring_state_loud_bg,
                Resource.Color.monitoring_state_loud_text),
            _ => (
                Resource.String.monitoring_state_calm,
                Resource.Color.monitoring_state_calm_bg,
                Resource.Color.monitoring_state_calm_text)
        };
        var text = GetString(textResource);
        _stateBadge.Text = text;
        _stateBadge.SetTextColor(new Android.Graphics.Color(GetColor(textColorResource)));
        _stateBadge.BackgroundTintList = ColorStateList.ValueOf(new Android.Graphics.Color(GetColor(backgroundResource)));
        _stateBadge.ContentDescription = string.Format(
            System.Globalization.CultureInfo.CurrentCulture,
            GetString(Resource.String.cd_monitoring_state_badge),
            text);
    }

    /// <summary>
    /// Индикация Child: статус ИИ плача, принятые настройки и состояние гейта передачи. Видна
    /// только роли Child при активной media-сессии; для Parent и вне сессии скрыта. Текст и
    /// contentDescription обновляются только при изменении, без обновлений на каждый Render.
    /// </summary>
    private void RenderChildIndicator(MediaSessionSnapshot? media)
    {
        if (_childIndicator is null)
        {
            return;
        }

        var hasChildData = media?.ChildCryStatus is not null || media?.ChildAppliedSettings is not null;
        if (_role is not DeviceRole.Child || media is null || !media.IsRunning || !hasChildData)
        {
            _childIndicator.Visibility = ViewStates.Gone;
            _lastChildIndicatorText = null;
            return;
        }

        var cryStatusText = GetString(MapChildCryStatus(media.ChildCryStatus));
        var cryAiText = string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            GetString(Resource.String.monitoring_child_cry_ai_format),
            cryStatusText);
        var settingsText = FormatChildAppliedSettings(media.ChildAppliedSettings);
        var transmitText = string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            GetString(Resource.String.monitoring_child_transmit_format),
            GetString(media.ChildTransmitGateOpen
                ? Resource.String.monitoring_child_transmit_open
                : Resource.String.monitoring_child_transmit_closed));
        var text = string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            GetString(Resource.String.monitoring_child_indicator_format),
            cryAiText,
            settingsText,
            transmitText);
        _childIndicator.Visibility = ViewStates.Visible;
        var changed = !string.Equals(_lastChildIndicatorText, text, StringComparison.Ordinal);
        SetTextIfChanged(_childIndicator, text, ref _lastChildIndicatorText);
        if (changed)
        {
            _childIndicator.ContentDescription = string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                GetString(Resource.String.cd_monitoring_child_indicator),
                text);
        }
    }

    private string FormatChildAppliedSettings(AudioDetectionSettingsSnapshot? settings)
    {
        if (settings is null)
        {
            return GetString(Resource.String.monitoring_child_settings_unknown);
        }

        return string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            GetString(Resource.String.monitoring_child_settings_format),
            GetString(MapSensitivityLabel(settings.Sensitivity)),
            GetString(settings.AutoCalibrate
                ? Resource.String.monitoring_child_settings_on
                : Resource.String.monitoring_child_settings_off),
            GetString(settings.CryAiEnabled
                ? Resource.String.monitoring_child_settings_on
                : Resource.String.monitoring_child_settings_off));
    }

    private static int MapChildCryStatus(CryAiDiagnosticsState? status)
    {
        if (status is not { } state)
        {
            return Resource.String.monitoring_child_cry_ai_unknown;
        }

        return state switch
        {
            CryAiDiagnosticsState.Active => Resource.String.monitoring_child_cry_ai_active,
            CryAiDiagnosticsState.WarmingUp => Resource.String.monitoring_child_cry_ai_warming_up,
            CryAiDiagnosticsState.Unavailable => Resource.String.monitoring_child_cry_ai_unavailable,
            CryAiDiagnosticsState.Off => Resource.String.monitoring_child_cry_ai_off,
            _ => Resource.String.monitoring_child_cry_ai_unknown
        };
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
