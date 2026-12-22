using BabyMonitor.Application.Abstractions.Audio;

namespace BabyMonitor.Application.Media;

/// <summary>
/// Потокобезопасное состояние полученных Child-ом настроек: медиа-цикл читает снимок без
/// блокировки, обработчик transport-потока заменяет ссылку целиком.
/// </summary>
internal sealed class ChildRuntimeSettings : ICryDetectionSettings
{
    private AudioDetectionSettingsSnapshot _current = AudioDetectionSettingsSnapshot.Default;

    public AudioDetectionSettingsSnapshot Current => Volatile.Read(ref _current);

    public bool CryAiEnabled => Current.CryAiEnabled;

    public void Update(AudioDetectionSettingsSnapshot settings) => Volatile.Write(ref _current, settings);
}
