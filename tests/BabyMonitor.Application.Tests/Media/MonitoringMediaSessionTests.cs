using System.Collections.Concurrent;
using BabyMonitor.Application.Media;
using BabyMonitor.Application.Monitoring;
using BabyMonitor.Domain.Devices;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// Поведение <see cref="MonitoringMediaSession.DisposeAsync"/>: ошибки освобождения кодека и
/// внешней зависимости не ломают best-effort очистку, а необязательный observer получает
/// исключения (тип исключения для безопасного лога в composition root).
/// </summary>
public sealed class MonitoringMediaSessionTests
{
    [Fact]
    public async Task DisposeAsync_с_наблюдателем_сообщает_ошибки_codec_и_dependency_и_не_бросает()
    {
        var harness = new Harness();
        var session = new MonitoringMediaSession(
            harness.CreateCoordinator(),
            new ThrowingDisposable(),
            new ThrowingAsyncDisposable(),
            harness.Observed.Enqueue);

        await session.DisposeAsync();

        Assert.Equal(2, harness.Observed.Count);
        Assert.Contains(harness.Observed, exception => exception is InvalidOperationException);
        Assert.Contains(harness.Observed, exception => exception is IOException);
    }

    [Fact]
    public async Task DisposeAsync_без_наблюдателя_проглатывает_ошибки_codec_и_dependency_best_effort()
    {
        var harness = new Harness();
        var codec = new ThrowingDisposable();
        var dependency = new ThrowingAsyncDisposable();
        var session = new MonitoringMediaSession(harness.CreateCoordinator(), codec, dependency);

        await session.DisposeAsync();
        await session.DisposeAsync();

        Assert.Equal(1, codec.DisposeCalls);
        Assert.Equal(1, dependency.DisposeCalls);
    }

    [Fact]
    public async Task DisposeAsync_с_падающим_наблюдателем_всё_равно_освобождает_dependency()
    {
        var harness = new Harness();
        var codec = new ThrowingDisposable();
        var dependency = new ThrowingAsyncDisposable();
        var session = new MonitoringMediaSession(
            harness.CreateCoordinator(),
            codec,
            dependency,
            _ => throw new ApplicationException("observer failed"));

        await session.DisposeAsync();

        Assert.Equal(1, codec.DisposeCalls);
        Assert.Equal(1, dependency.DisposeCalls);
    }

    private sealed class Harness
    {
        private readonly FakePeerDiscovery _discovery = new();
        private readonly FakePeerAdvertiser _advertiser = new();
        private readonly FakeRealtimeTransport _transport = new();
        private readonly FakeRealtimeTransportListener _listener = new();
        private readonly FakeAudioCapture _capture = new();
        private readonly FakeAudioPlayback _playback = new();
        private readonly FakeAudioCodec _codec = new();
        private readonly FakeConnectivityMonitor _connectivity = new();

        public ConcurrentQueue<Exception> Observed { get; } = new();

        public MonitoringMediaCoordinator CreateCoordinator() =>
            new(
                DeviceRole.Child,
                _discovery,
                _advertiser,
                _transport,
                _listener,
                _capture,
                _playback,
                _codec,
                _connectivity,
                new ReconnectPolicy(
                    maxAttempts: 1,
                    initialDelay: TimeSpan.FromMilliseconds(10),
                    maxDelay: TimeSpan.FromMilliseconds(20),
                    jitterRatio: 0),
                new FixedTimeProvider());
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 16, 0, 0, 0, TimeSpan.Zero);
    }

    private sealed class ThrowingDisposable : IDisposable
    {
        public int DisposeCalls { get; private set; }

        public void Dispose()
        {
            DisposeCalls++;
            throw new InvalidOperationException("codec dispose failed");
        }
    }

    private sealed class ThrowingAsyncDisposable : IAsyncDisposable
    {
        public int DisposeCalls { get; private set; }

        public ValueTask DisposeAsync()
        {
            DisposeCalls++;
            return ValueTask.FromException(new IOException("dependency dispose failed"));
        }
    }
}
