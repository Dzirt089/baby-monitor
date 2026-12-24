using BabyMonitor.Application.Abstractions.Audio;

namespace BabyMonitor.Application.Media;

/// <summary>
/// Потокобезопасное состояние полученных Child-ом настроек: медиа-цикл читает снимок без
/// блокировки, обработчик transport-потока заменяет ссылку целиком. Версия увеличивается на
/// каждое полученное сообщение Settings (включая повторный снимок), чтобы media-цикл мог
/// подтвердить SettingsAck только после фактического применения и публикации applied-снимка (M16).
/// </summary>
internal sealed class ChildRuntimeSettings : ICryDetectionSettings
{
    private readonly object _sync = new();
    private SettingsState _state = new(AudioDetectionSettingsSnapshot.Default, 0);
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public AudioDetectionSettingsSnapshot Current => Volatile.Read(ref _state).Settings;

    public bool CryAiEnabled => Current.CryAiEnabled;

    public long Version => Volatile.Read(ref _state).Version;

    /// <summary>Атомарно захватывает пару (снимок настроек, версия получения).</summary>
    public (AudioDetectionSettingsSnapshot Settings, long Version) Capture()
    {
        var state = Volatile.Read(ref _state);
        return (state.Settings, state.Version);
    }

    /// <summary>
    /// Задача, завершающаяся, когда состояние новее <paramref name="knownVersion"/>, либо при
    /// отмене токена: позволяет media-циклу применить настройки и отправить SettingsAck, не
    /// дожидаясь аудиокадра. Если обновление уже произошло, возвращается завершённая задача:
    /// иначе Settings, пришедший между Apply и регистрацией ожидания, терялся бы (гонка M16).
    /// </summary>
    public Task WaitForChangeAsync(long knownVersion, CancellationToken cancellationToken)
    {
        Task changedTask;
        lock (_sync)
        {
            if (Volatile.Read(ref _state).Version > knownVersion)
            {
                return Task.CompletedTask;
            }

            changedTask = _changed.Task;
        }

        return changedTask.WaitAsync(cancellationToken);
    }

    public void Update(AudioDetectionSettingsSnapshot settings)
    {
        TaskCompletionSource changed;
        lock (_sync)
        {
            var previous = _state;
            Volatile.Write(ref _state, new SettingsState(settings, previous.Version + 1));
            changed = _changed;
            _changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        changed.TrySetResult();
    }

    private sealed record SettingsState(AudioDetectionSettingsSnapshot Settings, long Version);
}
