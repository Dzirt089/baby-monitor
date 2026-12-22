using Android.Content;
using Android.Util;

namespace BabyMonitor.Platform.Android.Updates;

/// <summary>
/// Persisted-статус последней установки APK (SharedPreferences): переживает смерть процесса,
/// пока системный диалог подтверждения установки завершается. Без PII и секретов; UI забирает
/// статус один раз (<see cref="TakeLastStatus"/>) и очищает запись, чтобы не показывать его повторно.
/// </summary>
public sealed class AndroidUpdateInstallStatusStore
{
    private const string PreferencesName = "babymonitor_updates";
    private const string LastStatusKey = "last_install_status";
    private const string LastStatusAtKey = "last_install_status_at_unix_ms";
    private const string LogTag = "BabyMonitor.Updates";

    // Все экземпляры работают с одним SharedPreferences (PreferencesName), поэтому
    // чтение-изменение-запись сериализуется общим static lock, а не instance-полем.
    private static readonly object PreferencesLock = new();
    private readonly ISharedPreferences? _preferences;
    private readonly TimeProvider _timeProvider;

    /// <summary>Создаёт хранилище статуса установки.</summary>
    /// <param name="context">Android context приложения.</param>
    /// <param name="timeProvider">Источник времени; по умолчанию <see cref="TimeProvider.System"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> равен <see langword="null"/>.</exception>
    public AndroidUpdateInstallStatusStore(Context context, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        var applicationContext = context.ApplicationContext ?? context;
        _preferences = applicationContext.GetSharedPreferences(PreferencesName, FileCreationMode.Private);
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Сохраняет статус установки (UTC-время фиксируется TimeProvider-ом).</summary>
    /// <param name="status">Статус установки.</param>
    /// <param name="snapshot">Фактически записанный снимок статуса с временем в unix-ms.</param>
    public void Save(UpdateInstallStatus status, out UpdateInstallStatusSnapshot snapshot)
    {
        lock (PreferencesLock)
        {
            var recordedAtMilliseconds = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
            snapshot = new UpdateInstallStatusSnapshot(
                status,
                DateTimeOffset.FromUnixTimeMilliseconds(recordedAtMilliseconds));

            var editor = _preferences?.Edit();
            if (editor is null)
            {
                return;
            }

            editor.PutInt(LastStatusKey, (int)status);
            editor.PutLong(LastStatusAtKey, recordedAtMilliseconds);
            if (IsTerminal(status))
            {
                // Терминальный итог должен пережить смерть процесса receiver-а: Apply пишет
                // асинхронно, поэтому сохраняем синхронным Commit.
                if (!editor.Commit())
                {
                    Log.Warn(LogTag, "Install status commit failed.");
                }
            }
            else
            {
                editor.Apply();
            }
        }
    }

    /// <summary>Сохраняет статус установки, не возвращая снимок.</summary>
    /// <param name="status">Статус установки.</param>
    public void Save(UpdateInstallStatus status) => Save(status, out _);

    /// <summary>
    /// Возвращает последний сохранённый статус и очищает запись (одноразовое отображение в UI).
    /// Нетерминальный или повреждённый статус не удаляется.
    /// </summary>
    /// <returns>Снимок статуса либо <see langword="null"/>, если статуса нет/он повреждён/нетерминальный.</returns>
    public UpdateInstallStatusSnapshot? TakeLastStatus()
    {
        lock (PreferencesLock)
        {
            if (_preferences is null)
            {
                return null;
            }

            var statusValue = _preferences.GetInt(LastStatusKey, 0);
            var recordedAtMilliseconds = _preferences.GetLong(LastStatusAtKey, -1);
            if (!Enum.IsDefined(typeof(UpdateInstallStatus), statusValue) || recordedAtMilliseconds <= 0)
            {
                return null;
            }

            var status = (UpdateInstallStatus)statusValue;
            if (!IsTerminal(status))
            {
                return null;
            }

            UpdateInstallStatusSnapshot snapshot;
            try
            {
                snapshot = new UpdateInstallStatusSnapshot(
                    status,
                    DateTimeOffset.FromUnixTimeMilliseconds(recordedAtMilliseconds));
            }
            catch (ArgumentOutOfRangeException exception)
            {
                Log.Warn(LogTag, "Install status timestamp invalid: " + exception.GetType().Name);
                return null;
            }

            var editor = _preferences.Edit();
            editor?.Remove(LastStatusKey);
            editor?.Remove(LastStatusAtKey);
            editor?.Apply();
            return snapshot;
        }
    }

    /// <summary>
    /// Удаляет persisted-статус (например, после live-отображения в открытом UI), только если
    /// сохранён валидный терминальный снимок, совпадающий с ожидаемыми статусом и временем записи.
    /// </summary>
    /// <param name="expectedStatus">Статус доставленного live-снимка.</param>
    /// <param name="expectedRecordedAt">Момент записи доставленного live-снимка (UTC).</param>
    public void Clear(UpdateInstallStatus expectedStatus, DateTimeOffset expectedRecordedAt)
    {
        lock (PreferencesLock)
        {
            if (_preferences is null)
            {
                return;
            }

            var statusValue = _preferences.GetInt(LastStatusKey, 0);
            var recordedAtMilliseconds = _preferences.GetLong(LastStatusAtKey, -1);
            if (!Enum.IsDefined(typeof(UpdateInstallStatus), statusValue) || recordedAtMilliseconds <= 0)
            {
                return;
            }

            var status = (UpdateInstallStatus)statusValue;
            if (!IsTerminal(status))
            {
                return;
            }

            DateTimeOffset recordedAt;
            try
            {
                recordedAt = DateTimeOffset.FromUnixTimeMilliseconds(recordedAtMilliseconds);
            }
            catch (ArgumentOutOfRangeException exception)
            {
                Log.Warn(LogTag, "Install status timestamp invalid: " + exception.GetType().Name);
                return;
            }

            if (status != expectedStatus || recordedAt != expectedRecordedAt)
            {
                return;
            }

            var editor = _preferences.Edit();
            editor?.Remove(LastStatusKey);
            editor?.Remove(LastStatusAtKey);
            editor?.Apply();
        }
    }

    private static bool IsTerminal(UpdateInstallStatus status) =>
        status is UpdateInstallStatus.Succeeded
            or UpdateInstallStatus.Cancelled
            or UpdateInstallStatus.Failed;
}

/// <summary>Persisted-снимок статуса установки с временем записи (UTC).</summary>
/// <param name="Status">Статус установки.</param>
/// <param name="RecordedAt">Момент записи статуса.</param>
public readonly record struct UpdateInstallStatusSnapshot(UpdateInstallStatus Status, DateTimeOffset RecordedAt);
