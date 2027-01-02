using System.Globalization;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Net;
using Android.OS;
using Android.Util;
using Android.Views;
using Android.Widget;
using BabyMonitor.App.Composition;
using BabyMonitor.App.Presentation;
using BabyMonitor.Application.Abstractions.Monitoring;
using BabyMonitor.Application.Results;
using BabyMonitor.Application.Updates;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Platform.Android.ForegroundServices;
using OperationCanceledException = System.OperationCanceledException;

namespace BabyMonitor.App;

/// <summary>
/// Экран «Обновления» (009, ADR-0012): текущая/доступная версия, ручная проверка, скачивание и
/// установка через PackageInstaller (подтверждение пользователя обязательно), чекбокс авто-проверки.
/// Activity только связывает View и ViewModel; строки — в resources.
/// </summary>
[Activity(
    Label = "@string/update_label",
    Exported = false,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.KeyboardHidden)]
public sealed class UpdateActivity : PermissionActivity
{
    /// <summary>Intent extra: при открытии сразу выполнить ручную проверку обновлений.</summary>
    public const string ExtraAutoCheckOnOpen = "babymonitor.updates.auto_check_on_open";

    /// <summary>Intent extra: манифест уже найденного обновления передан из главного экрана.</summary>
    public const string ExtraPreloadedUpdate = "babymonitor.updates.preloaded_update";

    private const string ExtraPreloadedSchemaVersion = "babymonitor.updates.preloaded.schema_version";
    private const string ExtraPreloadedPackageId = "babymonitor.updates.preloaded.package_id";
    private const string ExtraPreloadedVersionName = "babymonitor.updates.preloaded.version_name";
    private const string ExtraPreloadedVersionCode = "babymonitor.updates.preloaded.version_code";
    private const string ExtraPreloadedApkAssetName = "babymonitor.updates.preloaded.apk_asset_name";
    private const string ExtraPreloadedSha256 = "babymonitor.updates.preloaded.sha256";
    private const string ExtraPreloadedSizeBytes = "babymonitor.updates.preloaded.size_bytes";
    private const string ExtraPreloadedNotes = "babymonitor.updates.preloaded.notes";
    private const string ExtraPreloadedPublishedAt = "babymonitor.updates.preloaded.published_at";

    private const string LogTag = "BabyMonitor.Updates";
    private static readonly int[] ProgressAnnounceMilestones = [25, 50, 75, 100];

    private readonly EventHandler _modelChangedHandler;
    private readonly CancellationTokenSource _lifetime = new();
    private UpdateViewModel? _model;
    private AndroidForegroundSessionHost? _sessionHost;
    private TextView? _currentVersion;
    private TextView? _availableVersion;
    private TextView? _updateSize;
    private TextView? _updateNotes;
    private TextView? _status;
    private TextView? _error;
    private TextView? _monitoringNotice;
    private ProgressBar? _progress;
    private TextView? _progressText;
    private CheckBox? _autoCheck;
    private Button? _check;
    private Button? _install;
    private AlertDialog? _mobileConfirmDialog;
    private Task? _initialCheck;
    private bool _suppressAutoCheck;
    private bool _monitoringActive;
    private bool _monitoringStateUnknown = true;
    private int _monitoringRefreshGeneration;
    private int _lastAnnouncedMilestone;

    /// <summary>Создаёт Activity.</summary>
    public UpdateActivity()
    {
        _modelChangedHandler = (_, _) => RunOnUiThread(Render);
    }

    /// <summary>Кладёт уже найденный манифест в Intent экрана обновлений (без повторной проверки).</summary>
    /// <param name="intent">Явный Intent UpdateActivity.</param>
    /// <param name="update">Найденное обновление.</param>
    public static void PutPreloadedUpdate(Intent intent, AppUpdateInfo update)
    {
        ArgumentNullException.ThrowIfNull(intent);
        ArgumentNullException.ThrowIfNull(update);
        var manifest = update.Manifest;
        intent.PutExtra(ExtraPreloadedUpdate, true);
        intent.PutExtra(ExtraPreloadedSchemaVersion, manifest.SchemaVersion);
        intent.PutExtra(ExtraPreloadedPackageId, manifest.PackageId);
        intent.PutExtra(ExtraPreloadedVersionName, manifest.VersionName);
        intent.PutExtra(ExtraPreloadedVersionCode, manifest.VersionCode);
        intent.PutExtra(ExtraPreloadedApkAssetName, manifest.ApkAssetName);
        intent.PutExtra(ExtraPreloadedSha256, manifest.Sha256);
        intent.PutExtra(ExtraPreloadedSizeBytes, manifest.SizeBytes);
        if (manifest.Notes is not null)
        {
            intent.PutExtra(ExtraPreloadedNotes, manifest.Notes);
        }

        if (manifest.PublishedAt is { } publishedAt)
        {
            intent.PutExtra(ExtraPreloadedPublishedAt, publishedAt.ToUnixTimeMilliseconds());
        }
    }

    /// <inheritdoc />
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        SetContentView(Resource.Layout.activity_update);
        EdgeToEdgeInsets.Apply(this);
        Title = GetString(Resource.String.update_title);
        ActionBar?.SetDisplayHomeAsUpEnabled(true);
        ActionBar?.SetHomeActionContentDescription(Resource.String.cd_update_back);

        _currentVersion = FindViewById<TextView>(Resource.Id.update_current_version);
        _availableVersion = FindViewById<TextView>(Resource.Id.update_available_version);
        _updateSize = FindViewById<TextView>(Resource.Id.update_size);
        _updateNotes = FindViewById<TextView>(Resource.Id.update_notes);
        _status = FindViewById<TextView>(Resource.Id.update_status);
        _error = FindViewById<TextView>(Resource.Id.update_error);
        _monitoringNotice = FindViewById<TextView>(Resource.Id.update_monitoring_notice);
        _progress = FindViewById<ProgressBar>(Resource.Id.update_progress);
        _progressText = FindViewById<TextView>(Resource.Id.update_progress_text);
        _autoCheck = FindViewById<CheckBox>(Resource.Id.update_auto_check);
        _check = FindViewById<Button>(Resource.Id.update_check);
        _install = FindViewById<Button>(Resource.Id.update_install);

        var updates = (Application as BabyMonitorApplication)?.Updates;
        if (updates is null)
        {
            // Composition root не инициализирован — экран не может работать, но не падает.
            Finish();
            return;
        }

        _sessionHost = ForegroundSessionHostFactory.Create(this);
        _sessionHost.SnapshotChanged += OnSessionSnapshotChanged;

        _model = updates.CreateViewModel(IsMonitoringActiveAsync);
        _model.Changed += _modelChangedHandler;
        _model.Initialize();

        _check!.Click += async (_, _) => await ExecuteAsync(token => _model.CheckAsync(token));
        _install!.Click += async (_, _) => await InstallWithChecksAsync();
        _autoCheck!.CheckedChange += OnAutoCheckChanged;

        var preloadedApplied = false;
        if (TryReadPreloadedManifest(Intent, out var preloadedManifest) && _model is not null)
        {
            _model.ApplyPreloadedUpdate(preloadedManifest!);
            preloadedApplied = true;
        }

        if (!preloadedApplied && _model is not null && Intent?.GetBooleanExtra(ExtraAutoCheckOnOpen, false) == true)
        {
            var checkModel = _model;
            _initialCheck = ExecuteAsync(token => checkModel.CheckAsync(token));
        }

        Render();
        _ = RefreshMonitoringStateAsync();
    }

    /// <inheritdoc />
    protected override void OnResume()
    {
        if (EnsureThemeCurrent())
        {
            return;
        }

        base.OnResume();
        _ = RefreshMonitoringStateAsync();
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
        _mobileConfirmDialog?.Dismiss();
        _mobileConfirmDialog = null;
        _lifetime.Cancel();
        if (_sessionHost is not null)
        {
            _sessionHost.SnapshotChanged -= OnSessionSnapshotChanged;
            _sessionHost.Dispose();
            _sessionHost = null;
        }

        if (_model is not null)
        {
            _model.Changed -= _modelChangedHandler;
            _model.Dispose();
            _model = null;
        }

        _lifetime.Dispose();
        base.OnDestroy();
    }

    private static bool TryReadPreloadedManifest(Intent? intent, out AppUpdateManifest? manifest)
    {
        manifest = null;
        if (intent?.GetBooleanExtra(ExtraPreloadedUpdate, false) != true)
        {
            return false;
        }

        var packageId = intent.GetStringExtra(ExtraPreloadedPackageId);
        var versionName = intent.GetStringExtra(ExtraPreloadedVersionName);
        var apkAssetName = intent.GetStringExtra(ExtraPreloadedApkAssetName);
        var sha256 = intent.GetStringExtra(ExtraPreloadedSha256);
        if (packageId is null || versionName is null || apkAssetName is null || sha256 is null)
        {
            return false;
        }

        DateTimeOffset? publishedAt = null;
        var publishedAtUnixMs = intent.GetLongExtra(ExtraPreloadedPublishedAt, long.MinValue);
        if (publishedAtUnixMs != long.MinValue)
        {
            try
            {
                publishedAt = DateTimeOffset.FromUnixTimeMilliseconds(publishedAtUnixMs);
            }
            catch (ArgumentOutOfRangeException)
            {
                publishedAt = null;
            }
        }

        var candidate = new AppUpdateManifest(
            intent.GetIntExtra(ExtraPreloadedSchemaVersion, 0),
            packageId,
            versionName,
            intent.GetIntExtra(ExtraPreloadedVersionCode, 0),
            apkAssetName,
            sha256,
            intent.GetLongExtra(ExtraPreloadedSizeBytes, 0),
            intent.GetStringExtra(ExtraPreloadedNotes),
            publishedAt);
        if (AppUpdateManifestValidator.Validate(candidate) is not null)
        {
            return false;
        }

        manifest = candidate;
        return true;
    }

    private void OnSessionSnapshotChanged(object? sender, ForegroundSessionSnapshot snapshot)
    {
        RunOnUiThread(() => ApplyMonitoringState(snapshot));
    }

    private bool IsMonitoringBlocked() => _monitoringActive || _monitoringStateUnknown;

    private async Task<bool> IsMonitoringActiveAsync(CancellationToken cancellationToken)
    {
        var host = _sessionHost;
        if (host is null)
        {
            // Fail-closed: без хоста состояние мониторинга проверить нельзя.
            return true;
        }

        try
        {
            var result = await host.GetSnapshotAsync(cancellationToken);
            if (!result.IsSuccess)
            {
                return result.Error?.Code != ForegroundSessionErrorCodes.NotRunning;
            }

            return result.Value is not null && !result.Value.IsTerminal;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Log.Warn(LogTag, "Monitoring state recheck failed: " + exception.GetType().Name);
            return true;
        }
    }

    private async Task RefreshMonitoringStateAsync()
    {
        if (_sessionHost is null || IsFinishing || IsDestroyed)
        {
            return;
        }

        var generation = ++_monitoringRefreshGeneration;
        try
        {
            var result = await _sessionHost.GetSnapshotAsync(_lifetime.Token);
            if (IsFinishing || IsDestroyed || generation != _monitoringRefreshGeneration)
            {
                // Более свежая проверка уже стартовала: устаревший ответ не должен
                // перезаписать актуальное состояние мониторинга (гонка OnResume/кнопок).
                return;
            }

            if (result.IsSuccess)
            {
                ApplyMonitoringState(result.Value);
            }
            else if (result.Error?.Code == ForegroundSessionErrorCodes.NotRunning)
            {
                ApplyMonitoringState(null);
            }
            else
            {
                Log.Warn(LogTag, "Monitoring state check failed: " + result.Error?.Code);
                ApplyMonitoringCheckFailed();
            }
        }
        catch (OperationCanceledException)
        {
            // Уход с экрана — штатная отмена.
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (generation != _monitoringRefreshGeneration)
            {
                return;
            }

            Log.Warn(LogTag, "Monitoring state check failed: " + exception.GetType().Name);
            ApplyMonitoringCheckFailed();
        }
    }

    private void ApplyMonitoringState(ForegroundSessionSnapshot? snapshot)
    {
        if (IsFinishing || IsDestroyed)
        {
            return;
        }

        _monitoringStateUnknown = false;
        _monitoringActive = snapshot is not null && !snapshot.IsTerminal;
        Render();
    }

    private void ApplyMonitoringCheckFailed()
    {
        if (IsFinishing || IsDestroyed)
        {
            return;
        }

        // Fail-closed: если состояние foreground-сессии неизвестно, установка запрещена.
        _monitoringStateUnknown = true;
        Render();
    }

    private async Task InstallWithChecksAsync()
    {
        if (_model is null || IsMonitoringBlocked())
        {
            return;
        }

        await RefreshMonitoringStateAsync();
        if (IsMonitoringBlocked() || _model is null || _model.IsBusy
            || _model.AvailableUpdate is not { } update
            || _model.Status is not UpdateScreenStatus.UpdateAvailable)
        {
            return;
        }

        if (IsMobileNetwork())
        {
            ShowMobileDownloadConfirmation(update);
            return;
        }

        await StartDownloadIfAllowedAsync();
    }

    private async Task StartDownloadIfAllowedAsync()
    {
        if (_model is null || IsFinishing || IsDestroyed)
        {
            return;
        }

        await RefreshMonitoringStateAsync();
        if (IsMonitoringBlocked() || _model is null || _model.IsBusy
            || _model.AvailableUpdate is null
            || _model.Status is not UpdateScreenStatus.UpdateAvailable)
        {
            return;
        }

        var model = _model;
        await ExecuteAsync(token => model.DownloadAndInstallAsync(token));
    }

    private void ShowMobileDownloadConfirmation(AppUpdateInfo update)
    {
        if (IsFinishing || IsDestroyed || _mobileConfirmDialog is { IsShowing: true })
        {
            return;
        }

        var builder = new AlertDialog.Builder(this);
        builder.SetTitle(Resource.String.update_mobile_confirm_title);
        builder.SetMessage(string.Format(
            CultureInfo.CurrentCulture,
            GetString(Resource.String.update_mobile_confirm_message),
            FormatMegabytes(update.Manifest.SizeBytes)));
        builder.SetPositiveButton(Resource.String.update_mobile_confirm_positive, (_, _) =>
        {
            _mobileConfirmDialog = null;
            _ = StartDownloadIfAllowedAsync();
        });
        builder.SetNegativeButton(Resource.String.update_mobile_confirm_negative, (_, _) =>
        {
            _mobileConfirmDialog = null;
        });
        var dialog = builder.Create();
        _mobileConfirmDialog = dialog;
        dialog?.Show();
    }

    private bool IsMobileNetwork()
    {
        try
        {
            var connectivityManager = (ConnectivityManager?)GetSystemService(ConnectivityService);
            var network = connectivityManager?.ActiveNetwork;
            if (connectivityManager is null || network is null)
            {
                return false;
            }

            var capabilities = connectivityManager.GetNetworkCapabilities(network);
            if (capabilities is null)
            {
                return false;
            }

            if (capabilities.HasTransport(TransportType.Wifi)
                || capabilities.HasTransport(TransportType.Ethernet))
            {
                return false;
            }

            return capabilities.HasTransport(TransportType.Cellular);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Log.Warn(LogTag, "Network type detection failed: " + exception.GetType().Name);
            return false;
        }
    }

    private static string FormatMegabytes(long sizeBytes)
    {
        var megabytes = sizeBytes > 0 ? sizeBytes / (1024d * 1024d) : 0d;
        return megabytes.ToString("0.0", CultureInfo.CurrentCulture);
    }

    private void OnAutoCheckChanged(object? sender, CompoundButton.CheckedChangeEventArgs args)
    {
        if (_suppressAutoCheck)
        {
            return;
        }

        _model?.SetAutoCheckEnabled(args.IsChecked);
    }

    private async Task ExecuteAsync(Func<CancellationToken, Task> action)
    {
        if (_model is null)
        {
            return;
        }

        try
        {
            await action(_lifetime.Token);
        }
        catch (OperationCanceledException)
        {
            // Уход с экрана во время проверки/загрузки — штатная отмена, не ошибка.
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Log.Warn(LogTag, "Update screen action failed: " + exception.GetType().Name);
        }
        finally
        {
            RunOnUiThread(Render);
        }
    }

    private void Render()
    {
        if (_model is null || IsFinishing || IsDestroyed)
        {
            return;
        }

        if (_currentVersion is not null)
        {
            _currentVersion.Text = string.Format(
                CultureInfo.CurrentCulture,
                GetString(Resource.String.update_current_version_format),
                _model.CurrentVersionName);
        }

        var update = _model.AvailableUpdate;
        if (_availableVersion is not null)
        {
            _availableVersion.Visibility = update is null ? ViewStates.Gone : ViewStates.Visible;
            if (update is not null)
            {
                _availableVersion.Text = string.Format(
                    CultureInfo.CurrentCulture,
                    GetString(Resource.String.update_latest_version_format),
                    update.Manifest.VersionName);
            }
        }

        RenderUpdateDetails(update);

        if (_monitoringNotice is not null)
        {
            if (_monitoringActive)
            {
                _monitoringNotice.Text = GetString(Resource.String.update_monitoring_active);
                _monitoringNotice.Visibility = ViewStates.Visible;
            }
            else if (_monitoringStateUnknown)
            {
                _monitoringNotice.Text = GetString(Resource.String.update_monitoring_unavailable);
                _monitoringNotice.Visibility = ViewStates.Visible;
            }
            else
            {
                _monitoringNotice.Visibility = ViewStates.Gone;
            }
        }

        if (_status is not null)
        {
            _status.Text = GetString(MapStatus(_model.Status));
        }

        if (_error is not null)
        {
            var hasError = !string.IsNullOrWhiteSpace(_model.ErrorCode);
            _error.Visibility = hasError ? ViewStates.Visible : ViewStates.Gone;
            if (hasError)
            {
                _error.Text = UserErrorFormatter.ForUser(
                    _model.ErrorCode,
                    _model.ErrorMessage,
                    GetString(Resource.String.update_status_failed));
            }
        }

        var downloading = _model.Status is UpdateScreenStatus.Downloading;
        var downloadPercent = (int)Math.Round(
            _model.DownloadProgress * 100d,
            MidpointRounding.AwayFromZero);
        if (_progress is not null)
        {
            _progress.Visibility = downloading ? ViewStates.Visible : ViewStates.Gone;
            _progress.Progress = downloadPercent;
        }

        if (_progressText is not null)
        {
            _progressText.Visibility = downloading ? ViewStates.Visible : ViewStates.Gone;
            if (downloading)
            {
                _progressText.Text = string.Format(
                    CultureInfo.CurrentCulture,
                    GetString(Resource.String.update_progress_percent_format),
                    downloadPercent);
                AnnounceProgressMilestone(downloadPercent);
            }
            else
            {
                _lastAnnouncedMilestone = 0;
            }
        }

        if (_autoCheck is not null)
        {
            _suppressAutoCheck = true;
            _autoCheck.Checked = _model.AutoCheckEnabled;
            _suppressAutoCheck = false;
            _autoCheck.Enabled = !_model.IsBusy;
        }

        if (_check is not null)
        {
            _check.Enabled = !_model.IsBusy;
        }

        if (_install is not null)
        {
            _install.Enabled = !_model.IsBusy
                && update is not null
                && _model.Status is UpdateScreenStatus.UpdateAvailable
                && !IsMonitoringBlocked();
        }
    }

    private void RenderUpdateDetails(AppUpdateInfo? update)
    {
        if (_updateSize is not null)
        {
            if (update?.Manifest is { SizeBytes: > 0 } manifest)
            {
                _updateSize.Visibility = ViewStates.Visible;
                _updateSize.Text = string.Format(
                    CultureInfo.CurrentCulture,
                    GetString(Resource.String.update_size_format),
                    FormatMegabytes(manifest.SizeBytes));
            }
            else
            {
                _updateSize.Visibility = ViewStates.Gone;
            }
        }

        if (_updateNotes is not null)
        {
            var notes = update?.Manifest.Notes;
            if (!string.IsNullOrWhiteSpace(notes))
            {
                _updateNotes.Visibility = ViewStates.Visible;
                _updateNotes.Text = string.Format(
                    CultureInfo.CurrentCulture,
                    GetString(Resource.String.update_notes_format),
                    notes.Trim());
            }
            else
            {
                _updateNotes.Visibility = ViewStates.Gone;
            }
        }
    }

    /// <summary>
    /// Озвучивает прогресс загрузки для TalkBack только на вехах 25/50/75/100, чтобы не читать
    /// каждый процент. Прогресс-бар скрыт от TalkBack; видимый текст обновляется каждый процент.
    /// </summary>
    private void AnnounceProgressMilestone(int downloadPercent)
    {
        if (_progressText is null)
        {
            return;
        }

        var milestone = 0;
        foreach (var candidate in ProgressAnnounceMilestones)
        {
            if (downloadPercent >= candidate)
            {
                milestone = candidate;
            }
        }

        if (milestone <= _lastAnnouncedMilestone)
        {
            return;
        }

        _lastAnnouncedMilestone = milestone;
#pragma warning disable CA1422 // AnnounceForAccessibility устарел на API 36, но для API 24–36 (мин. няня) — единственный способ озвучить прогресс TalkBack.
        _progressText.AnnounceForAccessibility(
            string.Format(
                CultureInfo.CurrentCulture,
                GetString(Resource.String.update_progress_percent_format),
                downloadPercent));
#pragma warning restore CA1422
    }

    private static int MapStatus(UpdateScreenStatus status) => status switch
    {
        UpdateScreenStatus.Checking => Resource.String.update_status_checking,
        UpdateScreenStatus.UpToDate => Resource.String.update_status_up_to_date,
        UpdateScreenStatus.UpdateAvailable => Resource.String.update_status_update_available,
        UpdateScreenStatus.Downloading => Resource.String.update_status_downloading,
        UpdateScreenStatus.InstallRequested => Resource.String.update_status_install_requested,
        UpdateScreenStatus.InstallSucceeded => Resource.String.update_status_install_succeeded,
        UpdateScreenStatus.InstallCancelled => Resource.String.update_status_install_cancelled,
        UpdateScreenStatus.InstallPending => Resource.String.update_status_install_pending,
        UpdateScreenStatus.Failed => Resource.String.update_status_failed,
        _ => Resource.String.update_status_idle
    };
}
