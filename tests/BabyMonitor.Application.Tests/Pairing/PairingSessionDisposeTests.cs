using BabyMonitor.Application.Abstractions.Security;
using BabyMonitor.Application.Pairing;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;

namespace BabyMonitor.Application.Tests.Pairing;

/// <summary>
/// P10: Dispose pairing-сессий не освобождает семафор, поэтому вызовы после Dispose и
/// конкурентный Dispose во время ConfirmAsync не дают ObjectDisposedException.
/// </summary>
public sealed class PairingSessionDisposeTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    private sealed class BlockingTrustedDeviceStore : ITrustedDeviceStore
    {
        private readonly TaskCompletionSource<bool> _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<bool> _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Entered => _entered.Task;

        public void Release() => _release.TrySetResult(true);

        public Task<Result<PairedDevice?>> FindAsync(string fingerprintSha256, CancellationToken cancellationToken) =>
            Task.FromResult(Result<PairedDevice?>.Success(null));

        public Task<Result<IReadOnlyList<PairedDevice>>> GetAllAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Result<IReadOnlyList<PairedDevice>>.Success(Array.Empty<PairedDevice>()));

        public async Task<Result> SaveAsync(PairedDevice device, CancellationToken cancellationToken)
        {
            _entered.TrySetResult(true);
            await _release.Task;
            return Result.Success();
        }

        public Task<Result> RemoveAsync(string fingerprintSha256, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success());

        public Task<Result<bool>> IsTrustedAsync(string fingerprintSha256, CancellationToken cancellationToken) =>
            Task.FromResult(Result<bool>.Success(false));
    }

    private static async Task<(ChildPairingSession Child, ParentPairingSession Parent)> CreateSessionsAsync()
    {
        var time = new MutableTimeProvider();
        var child = (await ChildPairingSession.CreateAsync(
            new FakePairingKeyStore(),
            new DeterministicEntropy(),
            time,
            None)).Value;
        var parent = (await ParentPairingSession.AcceptAsync(
            child.QrPayload,
            new FakePairingKeyStore(),
            time,
            None)).Value;
        return (child, parent);
    }

    [Fact]
    public async Task Parent_ConfirmAsync_после_Dispose_возвращает_invalid_state()
    {
        var (child, parent) = await CreateSessionsAsync();
        using (child)
        {
            var verification = parent.Verification;
            parent.Dispose();

            var result = await parent.ConfirmAsync(verification, true, new InMemoryTrustedDeviceStore(), None);

            Assert.False(result.IsSuccess);
            Assert.Equal(PairingErrorCodes.InvalidState, result.Error!.Code);
        }
    }

    [Fact]
    public async Task Child_HandleResponseAsync_после_Dispose_возвращает_invalid_state()
    {
        var (child, parent) = await CreateSessionsAsync();
        using (parent)
        {
            child.Dispose();

            var result = await child.HandleResponseAsync(parent.Response, None);

            Assert.False(result.IsSuccess);
            Assert.Equal(PairingErrorCodes.InvalidState, result.Error!.Code);
        }
    }

    [Fact]
    public async Task Child_ConfirmAsync_после_Dispose_возвращает_invalid_state()
    {
        var (child, parent) = await CreateSessionsAsync();
        using (parent)
        {
            var verification = (await child.HandleResponseAsync(parent.Response, None)).Value;
            child.Dispose();

            var result = await child.ConfirmAsync(verification, true, new InMemoryTrustedDeviceStore(), None);

            Assert.False(result.IsSuccess);
            Assert.Equal(PairingErrorCodes.InvalidState, result.Error!.Code);
        }
    }

    [Fact]
    public async Task Parent_Dispose_во_время_ConfirmAsync_не_даёт_ObjectDisposedException()
    {
        var (child, parent) = await CreateSessionsAsync();
        using (child)
        {
            var store = new BlockingTrustedDeviceStore();
            var confirmTask = parent.ConfirmAsync(parent.Verification, true, store, None);
            await store.Entered;

            parent.Dispose();
            store.Release();

            var result = await confirmTask;

            Assert.True(result.IsSuccess);
        }
    }

    [Fact]
    public async Task Child_Dispose_во_время_ConfirmAsync_не_даёт_ObjectDisposedException()
    {
        var (child, parent) = await CreateSessionsAsync();
        using (parent)
        {
            var verification = (await child.HandleResponseAsync(parent.Response, None)).Value;
            var store = new BlockingTrustedDeviceStore();
            var confirmTask = child.ConfirmAsync(verification, true, store, None);
            await store.Entered;

            child.Dispose();
            store.Release();

            var result = await confirmTask;

            Assert.True(result.IsSuccess);
        }
    }
}
