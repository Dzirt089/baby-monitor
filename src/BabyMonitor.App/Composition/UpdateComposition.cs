using Android.Content;
using Android.Util;
using BabyMonitor.App.Presentation;
using BabyMonitor.Application.Updates;
using BabyMonitor.Infrastructure.Updates;
using BabyMonitor.Platform.Android.Updates;
using UpdateCheckResult = BabyMonitor.Application.Results.Result<BabyMonitor.Application.Updates.AppUpdateInfo?>;

namespace BabyMonitor.App.Composition;

/// <summary>
/// Composition root обновлений (singleton на процесс, владелец — BabyMonitorApplication):
/// HttpClient с таймаутом 20 с, GitHub Releases source, APK downloader во внутреннем кэше,
/// Android-адаптеры версии/настроек/установки и AppUpdateCoordinator. Activity получает
/// ViewModel отсюда, а не собирает зависимости сама.
/// </summary>
internal sealed class UpdateComposition : IAsyncDisposable
{
    private const int HttpTimeoutSeconds = 20;
    private const string CacheSubdirectory = "updates";
    private const string UserAgentPrefix = "BabyMonitor/";
    private const string UpdatesPreferencesName = "babymonitor_updates";
    private const string LastAutoCheckAttemptKey = "last_auto_check_attempt_at_unix_ms";
    private const string LogTag = "BabyMonitor.Updates";
    private static readonly TimeSpan AutoCheckAttemptInterval = TimeSpan.FromHours(24);

    private readonly HttpClient _httpClient;
    private readonly IUpdateSettingsStore _settings;
    private readonly IAppVersionProvider _versionProvider;
    private readonly UpdateInstallStatusSource _installStatusSource;
    private readonly ISharedPreferences? _preferences;
    private readonly TimeProvider _timeProvider;
    private readonly string _installNotCompletedMessage;
    private readonly string _checkFailedMessage;
    private readonly string _installFailedMessage;
    private int _disposed;

    /// <summary>Создаёт composition root обновлений.</summary>
    /// <param name="context">Android context приложения.</param>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> равен <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">Недоступен каталог кэша приложения.</exception>
    public UpdateComposition(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var applicationContext = context.ApplicationContext ?? context;
        var timeProvider = TimeProvider.System;
        _timeProvider = timeProvider;
        _preferences = applicationContext.GetSharedPreferences(UpdatesPreferencesName, FileCreationMode.Private);

        _versionProvider = new AndroidAppVersionProvider(applicationContext);
        _settings = new AndroidUpdateSettingsStore(applicationContext);
        _installStatusSource = new UpdateInstallStatusSource(applicationContext);
        _installNotCompletedMessage = applicationContext.GetString(Resource.String.update_install_not_completed);
        _checkFailedMessage = applicationContext.GetString(Resource.String.update_check_failed_message);
        _installFailedMessage = applicationContext.GetString(Resource.String.update_install_failed_message);
        // Ручная проверка каждого redirect-перехода в UpdateHttpPolicy требует отключить
        // автоматическое следование редиректам HttpClient (I08).
        _httpClient = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(HttpTimeoutSeconds)
        };
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(
            UserAgentPrefix + _versionProvider.GetCurrentVersion().VersionName);

        var cacheDirectory = ResolveCacheDirectory(applicationContext);
        UpdateCacheMaintenance.CleanupStaleApks(cacheDirectory, timeProvider);

        var source = new GitHubReleaseUpdateSource(_httpClient, timeProvider);
        var downloader = new ApkUpdateDownloader(_httpClient, cacheDirectory, timeProvider);
        var installer = new AndroidApkUpdateInstaller(applicationContext);
        Coordinator = new AppUpdateCoordinator(
            source,
            downloader,
            installer,
            _versionProvider,
            _settings,
            timeProvider);
    }

    /// <summary>Application use case проверки/скачивания/установки обновлений.</summary>
    public AppUpdateCoordinator Coordinator { get; }

    /// <summary>Включена ли автопроверка (persisted настройка).</summary>
    public bool AutoCheckEnabled => _settings.AutoCheckEnabled;

    /// <summary>
    /// Проверяет, прошло ли 24 часа с последней попытки автоматической проверки (успешной или
    /// нет). Throttle хранится в SharedPreferences, поэтому не сбрасывается при пересоздании
    /// MainActivity и не зависит от числа открытий экрана.
    /// </summary>
    public bool IsAutomaticCheckDue()
    {
        if (!_settings.AutoCheckEnabled)
        {
            return false;
        }

        long lastAttemptUnixMs;
        try
        {
            lastAttemptUnixMs = _preferences?.GetLong(LastAutoCheckAttemptKey, 0) ?? 0;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Log.Warn(LogTag, "Auto check throttle read failed: " + exception.GetType().Name);
            return true;
        }

        if (lastAttemptUnixMs <= 0)
        {
            return true;
        }

        try
        {
            var lastAttempt = DateTimeOffset.FromUnixTimeMilliseconds(lastAttemptUnixMs);
            return _timeProvider.GetUtcNow() - lastAttempt >= AutoCheckAttemptInterval;
        }
        catch (ArgumentOutOfRangeException exception)
        {
            Log.Warn(LogTag, "Auto check throttle timestamp invalid: " + exception.GetType().Name);
            return true;
        }
    }

    /// <summary>Фиксирует момент автоматической проверки для суточного throttle.</summary>
    public void MarkAutomaticCheckAttempt()
    {
        try
        {
            var editor = _preferences?.Edit();
            if (editor is not null)
            {
                editor.PutLong(LastAutoCheckAttemptKey, _timeProvider.GetUtcNow().ToUnixTimeMilliseconds());
                editor.Apply();
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Log.Warn(LogTag, "Auto check throttle write failed: " + exception.GetType().Name);
        }
    }

    /// <summary>Создаёт ViewModel экрана обновлений (per-Activity).</summary>
    /// <param name="isMonitoringActiveAsync">Проверка активного сеанса мониторинга перед установкой.</param>
    public UpdateViewModel CreateViewModel(
        Func<CancellationToken, Task<bool>>? isMonitoringActiveAsync = null) =>
        new(
            Coordinator,
            _settings,
            _versionProvider,
            _installStatusSource,
            _installNotCompletedMessage,
            _checkFailedMessage,
            _installFailedMessage,
            isMonitoringActiveAsync);

    /// <summary>Фоновая автопроверка при запуске (throttle — внутри координатора).</summary>
    /// <param name="cancellationToken">Отмена при завершении Activity.</param>
    public Task<UpdateCheckResult> CheckAutomaticAsync(CancellationToken cancellationToken) =>
        Coordinator.CheckAsync(AppUpdateCheckTrigger.Automatic, cancellationToken);

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return ValueTask.CompletedTask;
        }

        _installStatusSource.Dispose();
        _httpClient.Dispose();
        return ValueTask.CompletedTask;
    }

    private static string ResolveCacheDirectory(Context context)
    {
        var cacheDirectory = context.CacheDir?.AbsolutePath;
        if (string.IsNullOrWhiteSpace(cacheDirectory))
        {
            throw new InvalidOperationException("Кэш приложения недоступен для загрузки обновлений.");
        }

        return Path.Combine(cacheDirectory, CacheSubdirectory);
    }
}
