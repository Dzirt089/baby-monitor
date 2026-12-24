using System.Globalization;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Util;
using Android.Views;
using Android.Widget;
using BabyMonitor.App.Composition;
using BabyMonitor.App.Presentation;
using BabyMonitor.Application.Abstractions.Monitoring;
using BabyMonitor.Application.Diagnostics;
using BabyMonitor.Application.Media;
using BabyMonitor.Application.Pairing;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Platform.Android.ForegroundServices;
using OperationCanceledException = System.OperationCanceledException;

namespace BabyMonitor.App;

/// <summary>
/// Экран диагностики (006 phase 2): роль, состояние foreground-сессии, последняя безопасная ошибка,
/// доверенные устройства (роль/fingerprint short/время) и версия приложения. Не показывает аудио,
/// секреты и персональные данные; media честно помечена как недоступная (005 phase 2 BLOCKED).
/// </summary>
[Activity(Label = "@string/diagnostics_label", Exported = false)]
public sealed class DiagnosticsActivity : PermissionActivity
{
    /// <summary>Intent extra с ролью (Child/Parent).</summary>
    public const string ExtraRole = "babymonitor.role";

    private readonly EventHandler _modelChangedHandler;
    private readonly CancellationTokenSource _lifetime = new();
    private AndroidForegroundSessionHost? _host;
    private DiagnosticsScreenModel? _model;
    private Task? _initialization;
    private DeviceRole _role;
    private bool _destroyed;
    private string? _renderedTrustedDevicesSignature;
    private string? _localErrorCode;
    private string? _localErrorMessage;

    private TextView? _roleText;
    private TextView? _foregroundText;
    private TextView? _roleMismatchNotice;
    private TextView? _mediaText;
    private TextView? _telemetryText;
    private TextView? _cryAiText;
    private TextView? _peerSettingsText;
    private TextView? _childCryAiText;
    private TextView? _lastErrorText;
    private TextView? _appVersionText;
    private TextView? _errorText;
    private ProgressBar? _progress;
    private LinearLayout? _trustedList;
    private TextView? _trustedEmpty;
    private Button? _refresh;
    private Button? _copy;

    /// <summary>Создаёт Activity.</summary>
    public DiagnosticsActivity()
    {
        _modelChangedHandler = (_, _) => RunOnUiThread(Render);
    }

    /// <inheritdoc />
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        _role = Intent?.GetStringExtra(ExtraRole) switch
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

        SetContentView(Resource.Layout.activity_diagnostics);
        EdgeToEdgeInsets.Apply(this);
        Title = GetString(Resource.String.diagnostics_title);
        ActionBar?.SetDisplayHomeAsUpEnabled(true);
        ActionBar?.SetHomeActionContentDescription(Resource.String.diagnostics_back);

        _roleText = FindViewById<TextView>(Resource.Id.diagnostics_role);
        _foregroundText = FindViewById<TextView>(Resource.Id.diagnostics_foreground);
        _roleMismatchNotice = FindViewById<TextView>(Resource.Id.diagnostics_role_mismatch);
        _mediaText = FindViewById<TextView>(Resource.Id.diagnostics_media);
        _telemetryText = FindViewById<TextView>(Resource.Id.diagnostics_telemetry);
        _cryAiText = FindViewById<TextView>(Resource.Id.diagnostics_cry_ai);
        _peerSettingsText = FindViewById<TextView>(Resource.Id.diagnostics_peer_settings);
        _childCryAiText = FindViewById<TextView>(Resource.Id.diagnostics_child_cry_ai);
        _lastErrorText = FindViewById<TextView>(Resource.Id.diagnostics_last_error);
        _appVersionText = FindViewById<TextView>(Resource.Id.diagnostics_app_version);
        _errorText = FindViewById<TextView>(Resource.Id.diagnostics_error);
        _progress = FindViewById<ProgressBar>(Resource.Id.diagnostics_progress);
        _trustedList = FindViewById<LinearLayout>(Resource.Id.diagnostics_trusted_list);
        _trustedEmpty = FindViewById<TextView>(Resource.Id.diagnostics_trusted_empty);
        _refresh = FindViewById<Button>(Resource.Id.diagnostics_refresh);
        _copy = FindViewById<Button>(Resource.Id.diagnostics_copy);

        var composition = DiagnosticsComposition.Create(this, _role);
        _host = composition.Host;
        _model = composition.Model;
        _model.Changed += _modelChangedHandler;

        _refresh!.Click += async (_, _) => await RefreshAsync();
        _copy!.Click += (_, _) => CopyDiagnosticsReport();

        _appVersionText!.Text = string.Format(
            CultureInfo.CurrentCulture,
            GetString(Resource.String.diagnostics_app_version_format),
            GetAppVersion());

        Render();
        _initialization = InitializeAsync();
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
    private async Task InitializeAsync()
    {
        try
        {
            await RefreshScreenAsync();
        }
        catch (OperationCanceledException exception)
        {
            // Уход с экрана во время первичного bind/refresh — штатная отмена, не ошибка.
            Log.Warn(nameof(DiagnosticsActivity), "Diagnostics initialization canceled: " + exception.GetType().Name);
        }
        catch (Exception exception)
        {
            // InitializeAsync — UI entry point: ошибка уже отображена через RefreshScreenAsync.
            Log.Warn(nameof(DiagnosticsActivity), "Diagnostics initialization failed: " + exception.GetType().Name);
            ShowDiagnosticsError("diagnostics.failed." + exception.GetType().Name, null);
        }
    }

    /// <inheritdoc />
    protected override void OnDestroy()
    {
        _destroyed = true;
        _lifetime.Cancel();
        if (_model is not null)
        {
            _model.Changed -= _modelChangedHandler;
            _model.Dispose();
            _model = null;
        }

        _host?.Dispose();
        _host = null;
        _lifetime.Dispose();
        base.OnDestroy();
    }

    private async Task RefreshScreenAsync()
    {
        if (_destroyed || _model is null)
        {
            return;
        }

        try
        {
            await _model.RefreshAsync(_lifetime.Token);
            ClearLocalError();
        }
        catch (OperationCanceledException exception)
        {
            // Уход с экрана/отмена обслуживания — штатная отмена, не ошибка.
            Log.Warn(nameof(DiagnosticsActivity), "Diagnostics refresh canceled: " + exception.GetType().Name);
        }
        catch (Exception exception)
        {
            // Экран диагностики не должен падать: локальная ошибка хранится отдельно и не
            // гасится следующим Render до явного успешного обновления.
            Log.Warn(nameof(DiagnosticsActivity), "Diagnostics refresh failed: " + exception.GetType().Name);
            ShowDiagnosticsError("diagnostics.failed." + exception.GetType().Name, null);
        }
        finally
        {
            Render();
        }
    }

    private async Task RefreshAsync()
    {
        if (_destroyed)
        {
            return;
        }

        await RefreshScreenAsync();
    }

    /// <summary>
    /// Копирует отчёт диагностики в буфер обмена. Отказ буфера (OEM/политика/нет сервиса)
    /// не должен ронять экран: пользователь получает Toast и может повторить или скопировать вручную.
    /// </summary>
    private void CopyDiagnosticsReport()
    {
        if (_destroyed)
        {
            return;
        }

        // Контракт: копируем только после первого Refresh. До него snapshot не построен, и отчёт
        // с одними «нет» ввёл бы поддержку в заблуждение — это маскировка отказа, а не диагностика.
        if (_model?.Snapshot is not { } snapshot)
        {
            ShowToast(Resource.String.diagnostics_copy_unavailable);
            return;
        }

        try
        {
            var foreground = snapshot.Foreground;
            if (foreground is not null && foreground.Role != _role)
            {
                foreground = null;
            }

            var buildType = (ApplicationInfo?.Flags & ApplicationInfoFlags.Debuggable) != 0
                ? "debug"
                : "release";
            var environment = new DiagnosticsEnvironment(
                Build.Model,
                Build.VERSION.Release,
                (int)Build.VERSION.SdkInt,
                buildType);
            var report = DiagnosticsReportBuilder.Build(
                _role,
                foreground,
                snapshot.TrustedDevices.Count,
                GetAppVersion(),
                environment,
                TimeProvider.System.GetUtcNow());
            if (string.IsNullOrWhiteSpace(report))
            {
                ShowToast(Resource.String.diagnostics_copy_unavailable);
                return;
            }

            var clipboard = (ClipboardManager?)GetSystemService(ClipboardService);
            if (clipboard is null)
            {
                ShowToast(Resource.String.diagnostics_copy_unavailable);
                return;
            }

            clipboard.PrimaryClip = ClipData.NewPlainText(
                GetString(Resource.String.diagnostics_copy_label),
                report);
            ShowToast(Resource.String.diagnostics_copied);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Копирование — вспомогательное действие: ошибка показывается Toast, а не роняет Activity.
            ShowToast(Resource.String.diagnostics_copy_unavailable);
            Log.Warn(nameof(DiagnosticsActivity), "Diagnostics copy failed: " + exception.GetType().Name);
        }
    }

    private void ShowToast(int messageResource)
    {
        Toast.MakeText(this, messageResource, ToastLength.Short)?.Show();
    }

    private void Render()
    {
        if (_destroyed || _model is null)
        {
            return;
        }

        var snapshot = _model.Snapshot;
        _roleText!.Text = string.Format(
            CultureInfo.CurrentCulture,
            GetString(Resource.String.diagnostics_role_format),
            GetString(_role is DeviceRole.Child
                ? Resource.String.monitoring_role_child
                : Resource.String.monitoring_role_parent));

        var foreground = snapshot?.Foreground;
        var foreignForeground = foreground is not null && foreground.Role != _role;
        var roleMismatchActive = foreignForeground && foreground is { IsTerminal: false };
        if (foreignForeground)
        {
            foreground = null;
        }

        if (_roleMismatchNotice is not null)
        {
            _roleMismatchNotice.Visibility = roleMismatchActive ? ViewStates.Visible : ViewStates.Gone;
        }

        _foregroundText!.Text = string.Format(
            CultureInfo.CurrentCulture,
            GetString(Resource.String.diagnostics_foreground_format),
            foreground is null
                ? GetString(Resource.String.diagnostics_foreground_none)
                : GetString(MapForegroundState(foreground.State)));

        var mediaState = foreground?.Media?.State;
        _mediaText!.Text = string.Format(
            CultureInfo.CurrentCulture,
            GetString(Resource.String.diagnostics_media_format),
            GetString(mediaState is null
                ? Resource.String.monitoring_media_state_idle
                : MediaStateLabels.ToResourceId(mediaState.Value)));
        var telemetry = foreground?.Media?.Telemetry;
        _telemetryText!.Text = telemetry is null
            ? GetString(Resource.String.diagnostics_telemetry_none)
            : string.Format(
                CultureInfo.InvariantCulture,
                GetString(Resource.String.diagnostics_telemetry_format),
                telemetry.SentFrames,
                telemetry.ReceivedFrames,
                telemetry.ReconnectAttempts,
                FormatUptime(telemetry.Uptime));

        RenderCryAi(foreground?.Media?.CryAiDiagnostics);
        RenderChildDelivery(foreground?.Media);

        _lastErrorText!.Text = string.Format(
            CultureInfo.CurrentCulture,
            GetString(Resource.String.diagnostics_last_error_format),
            foreground?.Error is { } lastError
                ? UserErrorFormatter.ForUser(
                    lastError.Code,
                    lastError.Message,
                    GetString(Resource.String.diagnostics_unexpected_error))
                : GetString(Resource.String.diagnostics_last_error_none));

        _progress!.Visibility = _model.IsBusy ? ViewStates.Visible : ViewStates.Gone;
        _refresh!.Enabled = !_model.IsBusy;
        _copy!.Enabled = !_model.IsBusy && snapshot is not null;

        var hasModelError = !string.IsNullOrWhiteSpace(_model.ErrorCode);
        var hasLocalError = !string.IsNullOrWhiteSpace(_localErrorCode);
        _errorText!.Visibility = hasModelError || hasLocalError ? ViewStates.Visible : ViewStates.Gone;
        if (hasModelError)
        {
            ShowErrorText(_model.ErrorCode, _model.ErrorMessage);
        }
        else if (hasLocalError)
        {
            ShowErrorText(_localErrorCode, _localErrorMessage);
        }

        RenderTrustedDevices(snapshot?.TrustedDevices ?? Array.Empty<PairedDeviceSummary>());
    }

    /// <summary>
    /// В UI и TalkBack выводится только человекочитаемое сообщение: сырой код остаётся в
    /// копируемом отчёте DiagnosticsReportBuilder, где он нужен поддержке.
    /// </summary>
    private void ShowDiagnosticsError(string? code, string? message)
    {
        _localErrorCode = code;
        _localErrorMessage = message;
        ShowErrorText(code, message);
    }

    private void ShowErrorText(string? code, string? message)
    {
        _errorText!.Visibility = ViewStates.Visible;
        _errorText.Text = UserErrorFormatter.ForUser(
            code,
            message,
            GetString(Resource.String.diagnostics_unexpected_error));
    }

    private void ClearLocalError()
    {
        _localErrorCode = null;
        _localErrorMessage = null;
    }

    private void RenderTrustedDevices(IReadOnlyList<PairedDeviceSummary> devices)
    {
        if (_trustedList is null || _trustedEmpty is null)
        {
            return;
        }

        var signature = BuildTrustedDevicesSignature(devices);
        if (string.Equals(_renderedTrustedDevicesSignature, signature, StringComparison.Ordinal))
        {
            return;
        }

        _renderedTrustedDevicesSignature = signature;
        _trustedList.RemoveAllViews();
        _trustedEmpty.Visibility = devices.Count == 0 ? ViewStates.Visible : ViewStates.Gone;

        foreach (var device in devices)
        {
            var item = new TextView(this)
            {
                Text = string.Format(
                    CultureInfo.CurrentCulture,
                    GetString(Resource.String.diagnostics_trusted_item_format),
                    GetString(device.PeerRole is DeviceRole.Child
                        ? Resource.String.monitoring_role_child
                        : Resource.String.monitoring_role_parent),
                    device.FingerprintShort,
                    device.PairedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)),
                TextSize = 15
            };
            var density = Resources?.DisplayMetrics?.Density ?? 1f;
            var verticalPadding = (int)Math.Round(10f * density);
            item.SetPadding(0, verticalPadding, 0, verticalPadding);
            item.SetLineSpacing(0f, 1.15f);
            _trustedList.AddView(item);
        }
    }

    private static string BuildTrustedDevicesSignature(IReadOnlyList<PairedDeviceSummary> devices)
    {
        if (devices.Count == 0)
        {
            return string.Empty;
        }

        return string.Join(
            ";",
            devices.Select(device => string.Concat(
                device.PeerRole.ToString(),
                "|",
                device.FingerprintSha256,
                "|",
                device.PairedAt.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture))));
    }

    private string GetAppVersion()
    {
        try
        {
            var packageInfo = PackageManager?.GetPackageInfo(PackageName!, 0);
            return packageInfo?.VersionName ?? "?";
        }
        catch (PackageManager.NameNotFoundException exception)
        {
            Log.Warn(nameof(DiagnosticsActivity), "App version unavailable: " + exception.GetType().Name);
            return "?";
        }
    }

    /// <summary>Форматирует uptime как чч:мм:сс; не падает на больших/отрицательных значениях.</summary>
    private static string FormatUptime(TimeSpan uptime)
    {
        if (uptime < TimeSpan.Zero)
        {
            uptime = TimeSpan.Zero;
        }

        var totalHours = (long)uptime.TotalHours;
        return string.Format(
            CultureInfo.InvariantCulture,
            "{0:00}:{1:00}:{2:00}",
            totalHours,
            uptime.Minutes,
            uptime.Seconds);
    }

    /// <summary>
    /// Строка ИИ плача показывается только для Parent-снимка с данными (после первого полученного
    /// кадра); для Child и до появления данных скрыта, чтобы не вводить в заблуждение.
    /// </summary>
    private void RenderCryAi(CryAiDiagnostics? cryAi)
    {
        if (_cryAiText is null)
        {
            return;
        }

        if (cryAi is null)
        {
            _cryAiText.Visibility = ViewStates.Gone;
            return;
        }

        _cryAiText.Visibility = ViewStates.Visible;
        _cryAiText.Text = string.Format(
            CultureInfo.CurrentCulture,
            GetString(Resource.String.diagnostics_cry_ai_format),
            GetString(MapCryAiState(cryAi.State)),
            cryAi.LastProbability is { } probability
                ? probability.ToString("F2", CultureInfo.InvariantCulture)
                : GetString(Resource.String.diagnostics_cry_ai_probability_unknown),
            GetString(cryAi.CryConfirmed
                ? Resource.String.diagnostics_cry_ai_yes
                : Resource.String.diagnostics_cry_ai_no));
    }

    /// <summary>
    /// Строки доставки настроек Parent → Child показываются только на Parent-снимке: для Child
    /// этих данных нет, а строки подтверждения/ИИ плача Child скрыты до появления снимка сеанса,
    /// чтобы не показывать ложные «нет».
    /// </summary>
    private void RenderChildDelivery(MediaSessionSnapshot? media)
    {
        if (_role is not DeviceRole.Parent)
        {
            HideChildDeliveryRows();
            return;
        }

        RenderPeerConfirmedSettings(media);
        RenderChildCryAi(media);
    }

    private void HideChildDeliveryRows()
    {
        if (_peerSettingsText is not null)
        {
            _peerSettingsText.Visibility = ViewStates.Gone;
        }

        if (_childCryAiText is not null)
        {
            _childCryAiText.Visibility = ViewStates.Gone;
        }
    }

    private void RenderPeerConfirmedSettings(MediaSessionSnapshot? media)
    {
        if (_peerSettingsText is null)
        {
            return;
        }

        if (media?.PeerConfirmedSettings is not { } settings)
        {
            _peerSettingsText.Visibility = ViewStates.Gone;
            return;
        }

        _peerSettingsText.Visibility = ViewStates.Visible;
        _peerSettingsText.Text = string.Format(
            CultureInfo.CurrentCulture,
            GetString(Resource.String.diagnostics_peer_settings_format),
            GetString(MapSensitivityLabel(settings.Sensitivity)),
            FormatYesNo(settings.AutoCalibrate),
            FormatYesNo(settings.CryAiEnabled));
    }

    private void RenderChildCryAi(MediaSessionSnapshot? media)
    {
        if (_childCryAiText is null)
        {
            return;
        }

        if (media is null
            || media.State is not (MediaSessionState.MediaFlowing
                or MediaSessionState.Degraded
                or MediaSessionState.Reconnecting))
        {
            // До фактического CryState/потока данных булевы поля по умолчанию false — не
            // показываем ложное «нет»; точный флаг наличия CryState требуется в Application.
            _childCryAiText.Visibility = ViewStates.Gone;
            return;
        }

        _childCryAiText.Visibility = ViewStates.Visible;
        _childCryAiText.Text = ChildCryStateAvailability.IsKnown(media)
            ? string.Format(
                CultureInfo.CurrentCulture,
                GetString(Resource.String.diagnostics_child_cry_ai_format),
                FormatYesNo(media.ChildCryActive),
                FormatYesNo(media.ChildCryConfirmed))
            : GetString(Resource.String.diagnostics_child_cry_ai_unknown);
    }

    private string FormatYesNo(bool value) => GetString(value
        ? Resource.String.diagnostics_yes
        : Resource.String.diagnostics_no);

    private static int MapSensitivityLabel(AudioSensitivityPreset preset) => preset switch
    {
        AudioSensitivityPreset.VeryLow => Resource.String.monitoring_sensitivity_very_low,
        AudioSensitivityPreset.Low => Resource.String.monitoring_sensitivity_low,
        AudioSensitivityPreset.High => Resource.String.monitoring_sensitivity_high,
        AudioSensitivityPreset.VeryHigh => Resource.String.monitoring_sensitivity_very_high,
        _ => Resource.String.monitoring_sensitivity_normal
    };

    private static int MapCryAiState(CryAiDiagnosticsState state) => state switch
    {
        CryAiDiagnosticsState.Off => Resource.String.diagnostics_cry_ai_off,
        CryAiDiagnosticsState.WarmingUp => Resource.String.diagnostics_cry_ai_warming_up,
        CryAiDiagnosticsState.Active => Resource.String.diagnostics_cry_ai_active,
        CryAiDiagnosticsState.Unavailable => Resource.String.diagnostics_cry_ai_unavailable,
        _ => Resource.String.diagnostics_cry_ai_unavailable
    };

    private static int MapForegroundState(MonitoringForegroundState state) => state switch
    {
        MonitoringForegroundState.Starting => Resource.String.monitoring_state_starting,
        MonitoringForegroundState.Running => Resource.String.monitoring_state_running,
        MonitoringForegroundState.Stopping => Resource.String.monitoring_state_stopping,
        MonitoringForegroundState.Stopped => Resource.String.monitoring_state_stopped,
        MonitoringForegroundState.Failed => Resource.String.monitoring_state_failed,
        _ => Resource.String.monitoring_state_initial
    };
}
