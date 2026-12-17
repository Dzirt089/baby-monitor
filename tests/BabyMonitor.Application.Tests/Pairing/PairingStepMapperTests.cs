using BabyMonitor.Application.Pairing;

namespace BabyMonitor.Application.Tests.Pairing;

/// <summary>
/// Индикатор «Шаг N из M» сопряжения: маппер фазы flow-сценария на пару (номер, всего).
/// Шаги отражают два реальных этапа обмена QR: приглашение → ответ → подтверждение кода,
/// поэтому Completed/Failed терминальны и шага не имеют (индикатор их не показывает).
/// </summary>
public sealed class PairingStepMapperTests
{
    [Theory]
    [InlineData(PairingFlowState.Idle)]
    [InlineData(PairingFlowState.WaitingForPeerResponse)]
    public void Idle_и_WaitingForPeerResponse_это_шаг_1_из_2(PairingFlowState state)
    {
        var step = PairingStepMapper.For(state);

        Assert.NotNull(step);
        Assert.Equal(1, step.Value.Number);
        Assert.Equal(2, step.Value.Total);
    }

    [Fact]
    public void AwaitingUserConfirmation_это_шаг_2_из_2()
    {
        var step = PairingStepMapper.For(PairingFlowState.AwaitingUserConfirmation);

        Assert.NotNull(step);
        Assert.Equal(2, step.Value.Number);
        Assert.Equal(2, step.Value.Total);
    }

    [Theory]
    [InlineData(PairingFlowState.Completed)]
    [InlineData(PairingFlowState.Failed)]
    public void Completed_и_Failed_без_шага(PairingFlowState state)
    {
        Assert.Null(PairingStepMapper.For(state));
    }
}
