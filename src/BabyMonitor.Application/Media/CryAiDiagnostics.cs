namespace BabyMonitor.Application.Media;

/// <summary>
/// Состояние гейта ИИ плача Parent (D14) для диагностики: по нему видно, участвует ли
/// нейроклассификатор в решении об attention или внимание определяется только DSP-порогом.
/// </summary>
public enum CryAiDiagnosticsState
{
    /// <summary>Тумблер «Распознавать плач (ИИ)» выключен — attention решает только DSP-порог.</summary>
    Off = 0,

    /// <summary>ИИ включён и доступен, но окно 0.975 с ещё не набрано или успешных инференсов не было.</summary>
    WarmingUp = 1,

    /// <summary>ИИ работает: attention = DSP-порог и подтверждение плача классификатором.</summary>
    Active = 2,

    /// <summary>Классификатор не создан или инференс неуспешен — DSP-fallback.</summary>
    Unavailable = 3,
}

/// <summary>
/// Immutable диагностика ИИ плача Parent: состояние гейта, вероятность класса «плач» последнего
/// успешного инференса и подтверждение плача политикой. Без аудиоданных и персональных данных.
/// </summary>
public sealed record CryAiDiagnostics
{
    /// <summary>Создаёт диагностику ИИ плача.</summary>
    /// <param name="state">Состояние гейта ИИ плача.</param>
    /// <param name="lastProbability">
    /// Вероятность плача 0..1 последнего успешного инференса; null — успешного инференса ещё не было.
    /// </param>
    /// <param name="cryConfirmed">
    /// Плач подтверждён политикой; true допустимо только для <see cref="CryAiDiagnosticsState.Active"/>.
    /// </param>
    /// <exception cref="ArgumentException">Неизвестное состояние или подтверждение при неактивном гейте.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Вероятность вне диапазона 0..1 или не число.</exception>
    public CryAiDiagnostics(CryAiDiagnosticsState state, float? lastProbability, bool cryConfirmed)
    {
        if (state is not (CryAiDiagnosticsState.Off
            or CryAiDiagnosticsState.WarmingUp
            or CryAiDiagnosticsState.Active
            or CryAiDiagnosticsState.Unavailable))
        {
            throw new ArgumentException("Неизвестное состояние ИИ плача.", nameof(state));
        }

        if (lastProbability is { } probability
            && (!float.IsFinite(probability) || probability < 0f || probability > 1f))
        {
            throw new ArgumentOutOfRangeException(
                nameof(lastProbability),
                lastProbability,
                "Вероятность плача должна быть конечной и в диапазоне 0..1.");
        }

        if (cryConfirmed && state is not CryAiDiagnosticsState.Active)
        {
            throw new ArgumentException(
                "Подтверждение плача допустимо только для активного ИИ плача.",
                nameof(cryConfirmed));
        }

        State = state;
        LastProbability = lastProbability;
        CryConfirmed = cryConfirmed;
    }

    /// <summary>Состояние гейта ИИ плача.</summary>
    public CryAiDiagnosticsState State { get; }

    /// <summary>Вероятность класса «плач» последнего успешного инференса (0..1); null — ещё не было.</summary>
    public float? LastProbability { get; }

    /// <summary>Плач подтверждён политикой (возможно только при <see cref="CryAiDiagnosticsState.Active"/>).</summary>
    public bool CryConfirmed { get; }
}
