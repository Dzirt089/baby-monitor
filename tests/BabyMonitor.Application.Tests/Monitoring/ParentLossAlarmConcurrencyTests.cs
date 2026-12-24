using BabyMonitor.Application.Monitoring;

namespace BabyMonitor.Application.Tests.Monitoring;

/// <summary>
/// M10: AlarmChanged вызывается вне lock, Reset синхронизирован с Evaluate/ReportPeerAlive,
/// IsRaised читается безопасно.
/// </summary>
public sealed class ParentLossAlarmConcurrencyTests
{
    [Fact]
    public async Task AlarmChanged_не_вызывается_под_lock_и_не_блокирует_ReportPeerAlive()
    {
        var time = new FakeTimeProvider();
        var alarm = new ParentLossAlarm(time, TimeSpan.FromSeconds(5));
        alarm.ReportPeerAlive();
        time.Advance(TimeSpan.FromSeconds(6));
        using var entered = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        alarm.AlarmChanged += (_, raised) =>
        {
            if (raised)
            {
                entered.Set();
                release.Wait(TimeSpan.FromSeconds(10));
            }
        };

        var evaluateTask = Task.Run(() => alarm.Evaluate());
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(5)), "AlarmChanged(true) не вызван");
            var reportTask = Task.Run(() =>
            {
                alarm.ReportPeerAlive();
                return alarm.IsRaised;
            });
            var completed = await Task.WhenAny(reportTask, Task.Delay(TimeSpan.FromSeconds(2)));
            Assert.True(
                ReferenceEquals(completed, reportTask),
                "AlarmChanged вызван под lock: ReportPeerAlive заблокирован");
            Assert.True(await reportTask);
        }
        finally
        {
            release.Set();
        }

        await evaluateTask.WaitAsync(TimeSpan.FromSeconds(5));
    }
}
