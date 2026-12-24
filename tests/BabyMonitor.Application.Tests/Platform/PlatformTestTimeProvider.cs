namespace BabyMonitor.Application.Tests.Platform;

/// <summary>Детерминированный TimeProvider для тестов Platform-логики.</summary>
internal sealed class PlatformTestTimeProvider : TimeProvider
{
    private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan delta) => _now += delta;
}
