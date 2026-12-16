using BabyMonitor.Application.Media;

namespace BabyMonitor.Application.Abstractions.Audio;

/// <summary>
/// Источник текущих настроек детектора громкости Parent (D13). Реализация кэширует immutable
/// <see cref="AudioLevelOptions"/> и заменяет ссылку при смене пресета или авто-калибровки;
/// координатор сравнивает ссылки, чтобы применять настройки на лету без перезапуска сеанса.
/// </summary>
public interface IAudioDetectionSettings
{
    /// <summary>
    /// Текущие настройки детектора. При смене настроек возвращается новый экземпляр, поэтому
    /// сравнение по ссылке обнаруживает изменение без подписки на события.
    /// </summary>
    AudioLevelOptions Current { get; }
}
