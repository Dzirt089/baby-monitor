using BabyMonitor.Application.Platform;

namespace BabyMonitor.Application.Tests.Platform;

/// <summary>P05: повтор регистрации network callback с exponential backoff и различением состояний.</summary>
public sealed class CallbackRegistrationRetryTests
{
    [Fact]
    public void Первая_попытка_разрешена_сразу()
    {
        var retry = new CallbackRegistrationRetry(new PlatformTestTimeProvider());

        Assert.True(retry.CanAttempt());
        Assert.False(retry.IsRegistered);
        Assert.Null(retry.NextAttemptAt);
    }

    [Fact]
    public void После_ошибки_повтор_запрещён_до_истечения_backoff_и_разрешён_после()
    {
        var time = new PlatformTestTimeProvider();
        var retry = new CallbackRegistrationRetry(
            time,
            initialDelay: TimeSpan.FromSeconds(1),
            maxDelay: TimeSpan.FromSeconds(10));

        var delay = retry.RecordFailure();

        Assert.Equal(TimeSpan.FromSeconds(1), delay);
        Assert.False(retry.IsRegistered);
        Assert.False(retry.CanAttempt());
        Assert.Equal(time.GetUtcNow() + TimeSpan.FromSeconds(1), retry.NextAttemptAt);

        time.Advance(TimeSpan.FromMilliseconds(999));
        Assert.False(retry.CanAttempt());

        time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.True(retry.CanAttempt());
    }

    [Fact]
    public void Backoff_растёт_экспоненциально_и_ограничен_maxDelay()
    {
        var time = new PlatformTestTimeProvider();
        var retry = new CallbackRegistrationRetry(
            time,
            initialDelay: TimeSpan.FromSeconds(1),
            maxDelay: TimeSpan.FromSeconds(5));

        Assert.Equal(TimeSpan.FromSeconds(1), retry.RecordFailure());
        Assert.Equal(TimeSpan.FromSeconds(2), retry.RecordFailure());
        Assert.Equal(TimeSpan.FromSeconds(4), retry.RecordFailure());
        Assert.Equal(TimeSpan.FromSeconds(5), retry.RecordFailure());
        Assert.Equal(TimeSpan.FromSeconds(5), retry.RecordFailure());
    }

    [Fact]
    public void Успешная_регистрация_останавливает_повторы_и_сбрасывает_backoff()
    {
        var time = new PlatformTestTimeProvider();
        var retry = new CallbackRegistrationRetry(time);

        retry.RecordFailure();
        retry.RecordSuccess();

        Assert.True(retry.IsRegistered);
        Assert.False(retry.CanAttempt());
        Assert.Null(retry.NextAttemptAt);
    }

    [Fact]
    public void Повторный_вызов_после_успеха_не_требует_новой_регистрации()
    {
        var retry = new CallbackRegistrationRetry(new PlatformTestTimeProvider(), initialDelay: TimeSpan.FromSeconds(1), maxDelay: TimeSpan.FromSeconds(2));
        retry.RecordFailure();
        retry.RecordSuccess();
        retry.RecordFailure();

        Assert.True(retry.IsRegistered);
        Assert.False(retry.CanAttempt());
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(-1, 10)]
    [InlineData(5, 1)]
    public void Некорректные_параметры_backoff_отклоняются(int initialSeconds, int maxSeconds)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CallbackRegistrationRetry(
            new PlatformTestTimeProvider(),
            initialDelay: TimeSpan.FromSeconds(initialSeconds),
            maxDelay: TimeSpan.FromSeconds(maxSeconds)));
    }
}
