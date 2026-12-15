using BabyMonitor.Application.Monitoring;

namespace BabyMonitor.Application.Tests.Monitoring;

/// <summary>Политика уведомления-тревоги Parent: подъём, подтверждение «Понял», снятие и сброс.</summary>
public sealed class ParentAlarmNotificationPolicyTests
{
    [Fact]
    public void Переход_false_true_поднимает_тревогу()
    {
        var policy = new ParentAlarmNotificationPolicy();

        var action = policy.Update(true);

        Assert.Equal(ParentAlarmNotificationAction.Raise, action);
        Assert.True(policy.IsActive);
        Assert.False(policy.IsAcknowledged);
    }

    [Fact]
    public void Повторный_true_при_активной_тревоге_ничего_не_меняет()
    {
        var policy = new ParentAlarmNotificationPolicy();
        Assert.Equal(ParentAlarmNotificationAction.Raise, policy.Update(true));

        var action = policy.Update(true);

        Assert.Equal(ParentAlarmNotificationAction.None, action);
        Assert.True(policy.IsActive);
        Assert.False(policy.IsAcknowledged);
    }

    [Fact]
    public void Переход_true_false_снимает_тревогу_и_сбрасывает_подтверждение()
    {
        var policy = new ParentAlarmNotificationPolicy();
        policy.Update(true);

        var action = policy.Update(false);

        Assert.Equal(ParentAlarmNotificationAction.Cancel, action);
        Assert.False(policy.IsActive);
        Assert.False(policy.IsAcknowledged);
    }

    [Fact]
    public void Acknowledge_при_активной_тревоге_подтверждает_и_снимает_её()
    {
        var policy = new ParentAlarmNotificationPolicy();
        policy.Update(true);

        var action = policy.Acknowledge();

        Assert.Equal(ParentAlarmNotificationAction.Cancel, action);
        Assert.False(policy.IsActive);
        Assert.True(policy.IsAcknowledged);
    }

    [Fact]
    public void Acknowledge_при_неактивной_тревоге_ничего_не_делает()
    {
        var policy = new ParentAlarmNotificationPolicy();

        var action = policy.Acknowledge();

        Assert.Equal(ParentAlarmNotificationAction.None, action);
        Assert.False(policy.IsActive);
        Assert.False(policy.IsAcknowledged);
    }

    [Fact]
    public void После_подтверждения_повторный_true_не_поднимает_а_false_сбрасывает_и_следующий_true_снова_поднимает()
    {
        var policy = new ParentAlarmNotificationPolicy();
        policy.Update(true);
        Assert.Equal(ParentAlarmNotificationAction.Cancel, policy.Acknowledge());

        Assert.Equal(ParentAlarmNotificationAction.None, policy.Update(true));
        Assert.False(policy.IsActive);
        Assert.True(policy.IsAcknowledged);

        Assert.Equal(ParentAlarmNotificationAction.Cancel, policy.Update(false));
        Assert.False(policy.IsActive);
        Assert.False(policy.IsAcknowledged);

        Assert.Equal(ParentAlarmNotificationAction.Raise, policy.Update(true));
        Assert.True(policy.IsActive);
        Assert.False(policy.IsAcknowledged);
    }

    [Fact]
    public void Reset_сбрасывает_активность_и_подтверждение_и_следующий_true_поднимает_тревогу()
    {
        var policy = new ParentAlarmNotificationPolicy();
        policy.Update(true);
        policy.Acknowledge();

        policy.Reset();

        Assert.False(policy.IsActive);
        Assert.False(policy.IsAcknowledged);
        Assert.Equal(ParentAlarmNotificationAction.Raise, policy.Update(true));
        Assert.True(policy.IsActive);
    }
}
