using BabyMonitor.Application.Platform;

namespace BabyMonitor.Application.Tests.Platform;

/// <summary>
/// P01: терминальный Failed Parent с активной тревогой сохраняет звук и уведомление до «Понял»;
/// решение об остановке звука/снятии уведомления вынесено в чистую политику.
/// </summary>
public sealed class ParentAlarmStopPolicyTests
{
    [Fact]
    public void Терминальная_тревога_Parent_сохраняется_только_если_она_реально_поднята()
    {
        Assert.True(ParentAlarmStopPolicy.ShouldRetainAlarmOnTerminalFailure(
            isParent: true,
            parentAlarmActive: true,
            alarmRaised: true));

        Assert.False(ParentAlarmStopPolicy.ShouldRetainAlarmOnTerminalFailure(
            isParent: true,
            parentAlarmActive: true,
            alarmRaised: false));
        Assert.False(ParentAlarmStopPolicy.ShouldRetainAlarmOnTerminalFailure(
            isParent: true,
            parentAlarmActive: false,
            alarmRaised: true));
        Assert.False(ParentAlarmStopPolicy.ShouldRetainAlarmOnTerminalFailure(
            isParent: false,
            parentAlarmActive: true,
            alarmRaised: true));
    }

    [Fact]
    public void При_keep_остановка_сессии_не_глушит_звук_не_сбрасывает_политику_и_не_снимает_уведомление()
    {
        var plan = ParentAlarmStopPolicy.DecideDismiss(
            keepAlarmOnStop: true,
            ownsSession: true,
            explicitStop: false);

        Assert.False(plan.StopSound);
        Assert.False(plan.ResetPolicy);
        Assert.False(plan.CancelNotification);
    }

    [Fact]
    public void Явная_остановка_снимает_alarm_даже_при_keep()
    {
        var plan = ParentAlarmStopPolicy.DecideDismiss(
            keepAlarmOnStop: true,
            ownsSession: false,
            explicitStop: true);

        Assert.True(plan.StopSound);
        Assert.True(plan.ResetPolicy);
        Assert.True(plan.CancelNotification);
    }

    [Fact]
    public void Обычная_остановка_своей_сессии_глушит_звук_и_снимает_уведомление()
    {
        var plan = ParentAlarmStopPolicy.DecideDismiss(
            keepAlarmOnStop: false,
            ownsSession: true,
            explicitStop: false);

        Assert.True(plan.StopSound);
        Assert.True(plan.ResetPolicy);
        Assert.True(plan.CancelNotification);
    }

    [Fact]
    public void Bind_only_экземпляр_не_снимает_standalone_уведомление_но_глушит_звук()
    {
        var plan = ParentAlarmStopPolicy.DecideDismiss(
            keepAlarmOnStop: false,
            ownsSession: false,
            explicitStop: false);

        Assert.True(plan.StopSound);
        Assert.True(plan.ResetPolicy);
        Assert.False(plan.CancelNotification);
    }
}
