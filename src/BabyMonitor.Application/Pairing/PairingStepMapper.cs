namespace BabyMonitor.Application.Pairing;

/// <summary>
/// Позиция пользовательского шага в сценарии сопряжения для индикатора «Шаг N из M».
/// Числа — однобазовые; <see cref="Total"/> — общее число шагов в сценарии.
/// </summary>
public readonly record struct PairingStep(int Number, int Total);

/// <summary>
/// Сопоставляет фазу flow-сценария сопряжения с позицией шага «N из M» для индикатора.
/// Сценарий состоит из двух реальных этапов обмена QR: «Шаг 1» — показ/сканирование приглашения
/// и ожидание ответа peer; «Шаг 2» — сравнение кода и подтверждение. Терминальные состояния
/// <see cref="PairingFlowState.Completed"/> и <see cref="PairingFlowState.Failed"/> шага не имеют,
/// потому что индикатор «Шаг N из M» на них скрывается.
/// </summary>
public static class PairingStepMapper
{
    /// <summary>Возвращает позицию шага для фазы состояния, или <see langword="null"/>, если шаг не отображается.</summary>
    /// <param name="state">Текущая фаза пользовательского сценария сопряжения.</param>
    /// <returns>Позиция шага, либо <see langword="null"/> для терминальных состояний.</returns>
    public static PairingStep? For(PairingFlowState state) => state switch
    {
        PairingFlowState.Idle => new PairingStep(1, 2),
        PairingFlowState.WaitingForPeerResponse => new PairingStep(1, 2),
        PairingFlowState.AwaitingUserConfirmation => new PairingStep(2, 2),
        PairingFlowState.Completed => null,
        PairingFlowState.Failed => null,
        _ => null
    };
}
