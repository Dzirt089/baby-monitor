using Android.Content;
using BabyMonitor.App.Presentation;
using BabyMonitor.Platform.Android.Updates;

namespace BabyMonitor.App.Composition;

/// <summary>
/// Adapter Platform→App для итога установки APK: подписка на live-статус receiver-а и одноразовое
/// чтение persisted-статуса. Прокидывает только enum-итог, без PII и секретов.
/// </summary>
internal sealed class UpdateInstallStatusSource : IUpdateInstallStatusSource, IDisposable
{
    private const string UpdatesPreferencesName = "babymonitor_updates";
    private const string LastInstallStatusKey = "last_install_status";
    private const string LastInstallStatusAtKey = "last_install_status_at_unix_ms";

    private readonly AndroidUpdateInstallStatusStore _store;
    private readonly ISharedPreferences? _preferences;
    private readonly EventHandler<UpdateInstallStatusChangedEventArgs> _platformHandler;
    private int _disposed;

    /// <summary>Создаёт адаптер статуса установки.</summary>
    /// <param name="context">Android context приложения.</param>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> равен <see langword="null"/>.</exception>
    public UpdateInstallStatusSource(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var applicationContext = context.ApplicationContext ?? context;
        _store = new AndroidUpdateInstallStatusStore(applicationContext);
        _preferences = applicationContext.GetSharedPreferences(UpdatesPreferencesName, FileCreationMode.Private);
        _platformHandler = OnPlatformStatusChanged;
        UpdateInstallStatusNotifier.StatusChanged += _platformHandler;
    }

    /// <inheritdoc />
    public event EventHandler<UpdateInstallOutcomeEventArgs>? OutcomeChanged;

    /// <inheritdoc />
    public UpdateInstallOutcome? TakeLastOutcome()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return null;
        }

        var snapshot = _store.TakeLastStatus();
        if (snapshot is not null)
        {
            return MapOutcome(snapshot.Value.Status);
        }

        // Platform-store отдаёт только терминальные статусы; PendingUserAction после
        // перезапуска процесса читаем напрямую из того же SharedPreferences, чтобы экран
        // предложил продолжить установку, а не оставался в idle (U14).
        return TakePendingOutcome();
    }

    private UpdateInstallOutcome? TakePendingOutcome()
    {
        try
        {
            if (_preferences is null)
            {
                return null;
            }

            var statusValue = _preferences.GetInt(LastInstallStatusKey, 0);
            var recordedAtUnixMs = _preferences.GetLong(LastInstallStatusAtKey, -1);
            if (statusValue != (int)UpdateInstallStatus.PendingUserAction || recordedAtUnixMs <= 0)
            {
                return null;
            }

            _ = DateTimeOffset.FromUnixTimeMilliseconds(recordedAtUnixMs);
            var editor = _preferences.Edit();
            editor?.Remove(LastInstallStatusKey);
            editor?.Remove(LastInstallStatusAtKey);
            editor?.Apply();
            return UpdateInstallOutcome.PendingUserAction;
        }
        catch (ArgumentOutOfRangeException exception)
        {
            Android.Util.Log.Warn(
                "BabyMonitor.Updates",
                "Pending install status timestamp invalid: " + exception.GetType().Name);
            return null;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        UpdateInstallStatusNotifier.StatusChanged -= _platformHandler;
    }

    private void OnPlatformStatusChanged(object? sender, UpdateInstallStatusChangedEventArgs args)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        var outcome = MapOutcome(args.Status);
        if (outcome is null)
        {
            return;
        }

        var handler = OutcomeChanged;
        if (handler is null)
        {
            // Экран обновлений закрыт: persisted-итог заберут при следующем открытии.
            return;
        }

        var delivery = new UpdateInstallOutcomeEventArgs(outcome.Value);
        handler.Invoke(this, delivery);
        if (delivery.Accepted && Volatile.Read(ref _disposed) == 0)
        {
            // Persisted-статус очищаем только после принятой live-доставки и только тот снимок,
            // который совпал по статусу и времени записи с доставленным (защита от гонки с новой записью).
            _store.Clear(args.Status, args.RecordedAt);
            ClearPendingOutcome(args.Status, args.RecordedAt);
        }
    }

    private void ClearPendingOutcome(UpdateInstallStatus status, DateTimeOffset recordedAt)
    {
        try
        {
            if (_preferences is null)
            {
                return;
            }

            var storedStatus = _preferences.GetInt(LastInstallStatusKey, 0);
            if (storedStatus != (int)UpdateInstallStatus.PendingUserAction)
            {
                return;
            }

            var storedAtUnixMs = _preferences.GetLong(LastInstallStatusAtKey, -1);
            if (status == UpdateInstallStatus.PendingUserAction)
            {
                var expectedUnixMs = recordedAt == default ? -1 : recordedAt.ToUnixTimeMilliseconds();
                if (storedAtUnixMs <= 0 || expectedUnixMs <= 0 || storedAtUnixMs != expectedUnixMs)
                {
                    return;
                }
            }

            var editor = _preferences.Edit();
            editor?.Remove(LastInstallStatusKey);
            editor?.Remove(LastInstallStatusAtKey);
            editor?.Apply();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Android.Util.Log.Warn(
                "BabyMonitor.Updates",
                "Pending install status cleanup failed: " + exception.GetType().Name);
        }
    }

    private static UpdateInstallOutcome? MapOutcome(UpdateInstallStatus status) => status switch
    {
        UpdateInstallStatus.Succeeded => UpdateInstallOutcome.Succeeded,
        UpdateInstallStatus.Cancelled => UpdateInstallOutcome.Cancelled,
        UpdateInstallStatus.Failed => UpdateInstallOutcome.Failed,
        UpdateInstallStatus.PendingUserAction => UpdateInstallOutcome.PendingUserAction,
        _ => null
    };
}
