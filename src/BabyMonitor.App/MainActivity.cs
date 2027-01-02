using System.Globalization;
using Android.App;
using Android.Content;
using Android.OS;
using Android.Util;
using Android.Views;
using Android.Widget;
using BabyMonitor.App.Composition;
using BabyMonitor.App.Presentation;
using BabyMonitor.Application.Abstractions.Monitoring;
using BabyMonitor.Application.Monitoring;
using BabyMonitor.Application.Updates;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Platform.Android.ForegroundServices;
using OperationCanceledException = System.OperationCanceledException;

namespace BabyMonitor.App;

/// <summary>
/// Экран выбора роли. Роль выбирается явно и передаётся в PairingActivity (006 phase 2);
/// скрытого default нет, сопряжение предшествует мониторингу. Здесь же — кнопка «О программе»
/// (обновления перенесены в окно About) и фоновая автопроверка обновлений при запуске: не
/// блокирует UI, работает по любой сети и суточный throttle проверяет Application-координатор,
/// пользователю при найденном обновлении показывается диалог.
/// </summary>
[Activity(Label = "@string/app_name", MainLauncher = true, Exported = true)]
public sealed class MainActivity : PermissionActivity
{
    private const string LogTag = "BabyMonitor.Updates";

    private CancellationTokenSource? _autoCheckCts;
    private Task? _autoCheckTask;
    private bool _skipAutoUpdateOnResume;
    private bool _batterySetupLaunchRequested;
    private bool _isResumed;
    private AlertDialog? _updateDialog;
    private AppUpdateInfo? _pendingUpdate;
    private readonly EventHandler _modelChangedHandler;
    private readonly CancellationTokenSource _lifetime = new();
    private AndroidForegroundSessionHost? _sessionHost;
    private MainScreenModel? _sessionModel;
    private View? _activeSession;
    private TextView? _activeSessionText;
    private string? _lastActiveSessionText;

    /// <summary>Создаёт Activity.</summary>
    public MainActivity()
    {
        _modelChangedHandler = (_, _) => RunOnUiThread(Render);
    }

    /// <inheritdoc />
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        SetContentView(Resource.Layout.activity_main);
        EdgeToEdgeInsets.Apply(this);

        FindViewById<View>(Resource.Id.role_child)!.Click += (_, _) => OpenPairing(DeviceRole.Child);
        FindViewById<View>(Resource.Id.role_parent)!.Click += (_, _) => OpenPairing(DeviceRole.Parent);
        FindViewById<Button>(Resource.Id.about_button)!.Click += (_, _) => OpenAbout();
        FindViewById<Button>(Resource.Id.main_help_button)!.Click += (_, _) => OpenTutorial();
        FindViewById<Button>(Resource.Id.main_tutorial_button)!.Click += (_, _) => OpenTutorial();
        FindViewById<Button>(Resource.Id.main_settings_button)!.Click += (_, _) => OpenSettings();

        _activeSession = FindViewById<View>(Resource.Id.main_active_session);
        _activeSessionText = FindViewById<TextView>(Resource.Id.main_active_session_text);
        FindViewById<Button>(Resource.Id.main_active_session_open)!.Click += (_, _) => OpenActiveMonitoring();
        var composition = MainComposition.Create(this);
        _sessionHost = composition.Host;
        _sessionModel = composition.Model;
        _sessionModel.Changed += _modelChangedHandler;
        if (_sessionHost is not null)
        {
            // Баннер активной сессии должен гаснуть/появляться сразу после Stop из уведомления
            // или старта с другого экрана, а не только при следующем OnResume.
            _sessionHost.SnapshotChanged += OnSessionSnapshotChanged;
        }

        if (savedInstanceState is null && TutorialSettingsStore.TryConsumeFirstRun(this))
        {
            _skipAutoUpdateOnResume = true;
            OpenTutorial();
        }
    }

    /// <inheritdoc />
    protected override void OnResume()
    {
        if (EnsureThemeCurrent())
        {
            return;
        }

        base.OnResume();
        _isResumed = true;
        RefreshActiveSession();
        if (TryOpenBatterySetupOnFirstRun())
        {
            return;
        }

        if (_pendingUpdate is not null)
        {
            var pendingUpdate = _pendingUpdate;
            _pendingUpdate = null;
            ShowUpdateAvailableDialog(pendingUpdate);
        }

        if (_skipAutoUpdateOnResume)
        {
            _skipAutoUpdateOnResume = false;
            return;
        }

        StartAutoUpdateCheck();
    }

    /// <inheritdoc />
    protected override void OnPause()
    {
        _isResumed = false;
        base.OnPause();
    }

    /// <inheritdoc />
    protected override void OnDestroy()
    {
        _isResumed = false;
        if (_updateDialog is not null)
        {
            _updateDialog.Dismiss();
            _updateDialog = null;
        }

        if (_autoCheckCts is not null)
        {
            _autoCheckCts.Cancel();
            _autoCheckCts.Dispose();
            _autoCheckCts = null;
        }

        _lifetime.Cancel();
        if (_sessionHost is not null)
        {
            _sessionHost.SnapshotChanged -= OnSessionSnapshotChanged;
        }

        if (_sessionModel is not null)
        {
            _sessionModel.Changed -= _modelChangedHandler;
            _sessionModel.Dispose();
            _sessionModel = null;
        }

        _sessionHost?.Dispose();
        _sessionHost = null;
        _lifetime.Dispose();
        base.OnDestroy();
    }

    private void OnSessionSnapshotChanged(object? sender, ForegroundSessionSnapshot snapshot)
    {
        RunOnUiThread(RefreshActiveSession);
    }

    private void OpenPairing(DeviceRole role)
    {
        var intent = new Intent(this, typeof(PairingActivity));
        intent.PutExtra(PairingActivity.ExtraRole, role.ToString());
        StartActivity(intent);
    }

    private void OpenAbout()
    {
        StartActivity(new Intent(this, typeof(AboutActivity)));
    }

    private void OpenSettings()
    {
        StartActivity(new Intent(this, typeof(SettingsActivity)));
    }

    private void OpenUpdateScreen(AppUpdateInfo? preloadedUpdate = null)
    {
        var intent = new Intent(this, typeof(UpdateActivity));
        if (preloadedUpdate is not null)
        {
            // Диалог «Доступно обновление»: передаём уже найденный манифест, чтобы экран
            // показал его без повторного сетевого CheckAsync (находка U18).
            intent.PutExtra(UpdateActivity.ExtraPreloadedUpdate, true);
            UpdateActivity.PutPreloadedUpdate(intent, preloadedUpdate);
        }

        StartActivity(intent);
    }

    private void OpenTutorial()
    {
        StartActivity(new Intent(this, typeof(TutorialActivity)));
    }

    /// <summary>
    /// Одноразово открывает мастер настройки батареи после обучения, если он ещё не пройден.
    /// Возвращает true, если мастер запущен: текущий OnResume не показывает обновление и не
    /// запускает автопроверку (_pendingUpdate сохраняется), а следующий OnResume после возврата
    /// из мастера выполняет обычную логику.
    /// </summary>
    private bool TryOpenBatterySetupOnFirstRun()
    {
        if (_batterySetupLaunchRequested
            || !TutorialSettingsStore.IsSeen(this)
            || BatterySetupSettingsStore.IsSeen(this))
        {
            return false;
        }

        _batterySetupLaunchRequested = true;
        StartActivity(new Intent(this, typeof(BatterySetupActivity)));
        return true;
    }

    /// <summary>
    /// F20: в OnResume проверяет активную foreground-сессию через <see cref="MainScreenModel"/> и
    /// показывает баннер возврата к мониторингу. Не блокирует UI; отмена при уходе с экрана штатная.
    /// </summary>
    private void RefreshActiveSession()
    {
        _ = RefreshActiveSessionAsync();
    }

    private async Task RefreshActiveSessionAsync()
    {
        if (_sessionModel is null)
        {
            return;
        }

        try
        {
            await _sessionModel.RefreshAsync(_lifetime.Token);
        }
        catch (OperationCanceledException)
        {
            // Уход с экрана — штатная отмена, не ошибка.
        }
        catch (Exception exception)
        {
            Log.Warn(LogTag, "Active session refresh failed: " + exception.GetType().Name);
        }
        finally
        {
            RunOnUiThread(Render);
        }
    }

    private void OpenActiveMonitoring()
    {
        var role = _sessionModel?.ActiveRole ?? DeviceRole.Unknown;
        if (role is not (DeviceRole.Child or DeviceRole.Parent))
        {
            return;
        }

        var intent = new Intent(this, typeof(MonitoringActivity));
        intent.PutExtra(MonitoringActivity.ExtraRole, role.ToString());
        StartActivity(intent);
    }

    private void Render()
    {
        if (_sessionModel is null || _activeSession is null)
        {
            return;
        }

        var active = _sessionModel.HasActiveSession && _sessionModel.ActiveRole is DeviceRole.Child or DeviceRole.Parent;
        _activeSession.Visibility = active ? ViewStates.Visible : ViewStates.Gone;
        if (!active || _activeSessionText is null)
        {
            return;
        }

        var roleText = GetString(_sessionModel.ActiveRole == DeviceRole.Child
            ? Resource.String.monitoring_role_child
            : Resource.String.monitoring_role_parent);
        var text = string.Format(
            CultureInfo.InvariantCulture,
            GetString(Resource.String.main_active_session_format),
            roleText);
        if (string.Equals(_lastActiveSessionText, text, StringComparison.Ordinal))
        {
            return;
        }

        _lastActiveSessionText = text;
        _activeSessionText.Text = text;
    }

    /// <summary>
    /// Запускает фоновую автопроверку обновлений, если она включена. Суточный throttle
    /// выполняет AppUpdateCoordinator; проверка не блокирует UI и не мешает мониторингу.
    /// </summary>
    private void StartAutoUpdateCheck()
    {
        var updates = (Application as BabyMonitorApplication)?.Updates;
        if (updates is null || !updates.AutoCheckEnabled || !updates.IsAutomaticCheckDue())
        {
            return;
        }

        if (_autoCheckCts is not null)
        {
            _autoCheckCts.Cancel();
            _autoCheckCts.Dispose();
        }

        _autoCheckCts = new CancellationTokenSource();
        _autoCheckTask = RunAutoUpdateCheckAsync(updates, _autoCheckCts.Token);
    }

    private async Task RunAutoUpdateCheckAsync(UpdateComposition updates, CancellationToken cancellationToken)
    {
        try
        {
            var result = await updates.CheckAutomaticAsync(cancellationToken);
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            updates.MarkAutomaticCheckAttempt();
            if (!result.IsSuccess)
            {
                Log.Warn(LogTag, "Auto update check failed: " + result.Error?.Code);
                return;
            }

            if (result.Value is null)
            {
                return;
            }

            RunOnUiThread(() => ShowUpdateAvailableDialog(result.Value));
        }
        catch (OperationCanceledException)
        {
            // Уход с экрана — штатная отмена фоновой проверки, не ошибка.
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Log.Warn(LogTag, "Auto update check failed: " + exception.GetType().Name);
        }
    }

    private void ShowUpdateAvailableDialog(AppUpdateInfo update)
    {
        if (IsFinishing || IsDestroyed)
        {
            return;
        }

        if (!_isResumed)
        {
            _pendingUpdate = update;
            return;
        }

        if (_updateDialog is { IsShowing: true })
        {
            return;
        }

        var builder = new AlertDialog.Builder(this)!;
        builder.SetTitle(GetString(Resource.String.update_available_title));
        builder.SetMessage(string.Format(
            CultureInfo.InvariantCulture,
            GetString(Resource.String.update_available_message),
            update.Manifest.VersionName));
        builder.SetPositiveButton(
            GetString(Resource.String.update_available_now),
            (_, _) =>
            {
                _updateDialog = null;
                OpenUpdateScreen(preloadedUpdate: update);
            });
        builder.SetNegativeButton(GetString(Resource.String.update_available_later), (_, _) => { });
        var dialog = builder.Create();
        _updateDialog = dialog;
        dialog?.Show();
    }
}
