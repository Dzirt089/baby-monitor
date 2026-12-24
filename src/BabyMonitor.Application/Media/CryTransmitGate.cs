namespace BabyMonitor.Application.Media;

/// <summary>
/// Гейт передачи аудио Child по подтверждённому плачу: при включённом и доступном ИИ передача
/// открыта только после подтверждения плача и удерживается <c>holdDuration</c> после последнего
/// подтверждения. При выключенном ИИ или недоступном классификаторе передача всегда открыта
/// (безопасный fallback, чтобы ребёнок не оставался «тихим» из-за сбоя модели). Время берётся
/// из <see cref="TimeProvider"/>.
/// </summary>
public sealed class CryTransmitGate
{
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _holdDuration;
    private DateTimeOffset? _lastConfirmedAt;

    /// <summary>Создаёт гейт передачи по плачу.</summary>
    /// <param name="timeProvider">Инжектированное время (fake в тестах).</param>
    /// <param name="holdDuration">Сколько гейт остаётся открытым после последнего подтверждения плача.</param>
    /// <exception cref="ArgumentNullException"><paramref name="timeProvider"/> равен null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="holdDuration"/> не положителен.</exception>
    public CryTransmitGate(TimeProvider timeProvider, TimeSpan holdDuration)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        if (holdDuration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(holdDuration),
                holdDuration,
                "Длительность удержания гейта должна быть больше нуля.");
        }

        _timeProvider = timeProvider;
        _holdDuration = holdDuration;
    }

    /// <summary>true — передача аудио в данный момент разрешена.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>
    /// Обновляет состояние гейта по текущему сигналу плача, настройке ИИ и доступности
    /// классификатора.
    /// </summary>
    /// <param name="signal">Текущий сигнал ИИ плача (активность и подтверждение).</param>
    /// <param name="cryAiEnabled">Включён ли тумблер «Распознавать плач (ИИ)».</param>
    /// <param name="classifierAvailable">Доступен ли нейроклассификатор.</param>
    /// <returns>true — кадр разрешено кодировать и передавать.</returns>
    public bool Update(CrySignal signal, bool cryAiEnabled, bool classifierAvailable)
    {
        if (!cryAiEnabled || !classifierAvailable)
        {
            // Безопасный fallback: без ИИ или при недоступной модели передача всегда открыта.
            // История подтверждения сбрасывается, чтобы после повторного включения ИИ гейт
            // снова был закрыт до нового подтверждения плача.
            _lastConfirmedAt = null;
            IsOpen = true;
            return true;
        }

        if (signal.Confirmed)
        {
            _lastConfirmedAt = _timeProvider.GetUtcNow();
            IsOpen = true;
            return true;
        }

        if (_lastConfirmedAt is { } lastConfirmedAt
            && _timeProvider.GetUtcNow() - lastConfirmedAt < _holdDuration)
        {
            IsOpen = true;
            return true;
        }

        IsOpen = false;
        return false;
    }
}
