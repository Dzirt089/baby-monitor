using System.Threading.Channels;

namespace BabyMonitor.Infrastructure.Tests.Signaling;

/// <summary>
/// Управляемый поток для детерминированных тестов signaling-соединения: позволяет блокировать
/// записи/чтения, выбрасывать ошибки flush/dispose и проверять число обращений.
/// </summary>
internal sealed class ScriptedStream : Stream
{
    private readonly object _sync = new();
    private readonly Channel<byte[]> _reads = Channel.CreateUnbounded<byte[]>();
    private readonly CancellationTokenSource _disposedCts = new();
    private byte[]? _pendingRead;

    public List<byte[]> Writes { get; } = [];

    public int WriteCalls { get; private set; }

    public int FlushCalls { get; private set; }

    public int DisposeCount { get; private set; }

    public bool IsDisposed { get; private set; }

    public CancellationToken DisposedToken => _disposedCts.Token;

    public Func<FlushContext, ValueTask>? OnFlush { get; set; }

    public Func<WriteContext, ValueTask>? OnWrite { get; set; }

    public Func<Exception?>? DisposeFailure { get; set; }

    private int _activeWrites;

    public int ActiveWrites => Volatile.Read(ref _activeWrites);

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public void EnqueueRead(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        _reads.Writer.TryWrite(bytes);
    }

    public void CompleteReads() => _reads.Writer.TryComplete();

    public override void Flush() => throw new NotSupportedException();

    public override Task FlushAsync(CancellationToken cancellationToken)
    {
        FlushCalls++;
        if (OnFlush is { } handler)
        {
            return handler(new FlushContext(cancellationToken)).AsTask();
        }

        return Task.CompletedTask;
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        while (true)
        {
            if (_pendingRead is { Length: > 0 })
            {
                var take = Math.Min(buffer.Length, _pendingRead.Length);
                _pendingRead.AsSpan(0, take).CopyTo(buffer.Span);
                _pendingRead = take == _pendingRead.Length ? null : _pendingRead[take..];
                return take;
            }

            byte[]? chunk;
            try
            {
                if (!await _reads.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    return 0;
                }
            }
            catch (OperationCanceledException) when (IsDisposed)
            {
                return 0;
            }

            if (!_reads.Reader.TryRead(out chunk))
            {
                continue;
            }

            if (chunk.Length == 0)
            {
                return 0;
            }

            _pendingRead = chunk;
        }
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _activeWrites);
        try
        {
            WriteCalls++;
            lock (_sync)
            {
                Writes.Add(buffer.ToArray());
            }

            if (OnWrite is { } handler)
            {
                await handler(new WriteContext(buffer, cancellationToken, DisposedToken)).ConfigureAwait(false);
            }
        }
        finally
        {
            Interlocked.Decrement(ref _activeWrites);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            DisposeCount++;
            IsDisposed = true;
            _reads.Writer.TryComplete();
            _disposedCts.Cancel();
            var failure = DisposeFailure?.Invoke();
            base.Dispose(disposing);
            if (failure is not null)
            {
                throw failure;
            }

            return;
        }

        base.Dispose(disposing);
    }

    public override ValueTask DisposeAsync()
    {
        Dispose(true);
        return ValueTask.CompletedTask;
    }
}

internal sealed record FlushContext(CancellationToken CancellationToken);

internal sealed record WriteContext(
    ReadOnlyMemory<byte> Buffer,
    CancellationToken CancellationToken,
    CancellationToken DisposedToken);
