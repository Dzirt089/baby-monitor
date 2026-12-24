using BabyMonitor.Application.Abstractions.Security;
using BabyMonitor.Application.Pairing;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;

namespace BabyMonitor.Application.Tests.Pairing;

/// <summary>
/// P11: Dispose модели во время активной асинхронной операции не оставляет созданную сессию
/// (утечка эфемерного ключа) и переводит модель в Failed с invalid_state без гонок семафора.
/// </summary>
public sealed class PairingScreenModelDisposeTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    private sealed class BlockingSignKeyStore : IPairingKeyStore, IDisposable
    {
        private readonly FakePairingKeyStore _inner = new();
        private readonly TaskCompletionSource<bool> _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<bool> _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Entered => _entered.Task;

        public void Release() => _release.TrySetResult(true);

        public Task<Result<DeviceIdentityPublicKey>> GetOrCreateIdentityAsync(CancellationToken cancellationToken) =>
            _inner.GetOrCreateIdentityAsync(cancellationToken);

        public async Task<Result<byte[]>> SignAsync(byte[] data, CancellationToken cancellationToken)
        {
            _entered.TrySetResult(true);
            await _release.Task.ConfigureAwait(false);
            return await _inner.SignAsync(data, cancellationToken).ConfigureAwait(false);
        }

        public void Dispose() => _inner.Dispose();
    }

    private sealed class BlockingSaveTrustedDeviceStore : ITrustedDeviceStore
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
            await _release.Task.ConfigureAwait(false);
            return Result.Success();
        }

        public Task<Result> RemoveAsync(string fingerprintSha256, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success());

        public Task<Result<bool>> IsTrustedAsync(string fingerprintSha256, CancellationToken cancellationToken) =>
            Task.FromResult(Result<bool>.Success(false));
    }

    [Fact]
    public async Task Child_Dispose_во_время_CreateInvitation_не_оставляет_сессию()
    {
        using var keys = new BlockingSignKeyStore();
        using var model = new ChildPairingScreenModel(
            keys,
            new DeterministicEntropy(),
            new InMemoryTrustedDeviceStore(),
            new MutableTimeProvider());
        var createTask = model.CreateInvitationAsync(None);
        await keys.Entered;

        model.Dispose();
        keys.Release();
        await createTask;

        Assert.False(model.IsBusy);
        Assert.Equal(PairingFlowState.Failed, model.State);
        Assert.Equal(PairingErrorCodes.InvalidState, model.ErrorCode);
        Assert.Null(model.QrPayload);
    }

    [Fact]
    public async Task Parent_Dispose_во_время_AcceptInvitation_не_оставляет_сессию()
    {
        var time = new MutableTimeProvider();
        using var childKeys = new FakePairingKeyStore();
        using var child = (await ChildPairingSession.CreateAsync(
            childKeys,
            new DeterministicEntropy(),
            time,
            None)).Value;
        using var parentKeys = new BlockingSignKeyStore();
        using var model = new ParentPairingScreenModel(parentKeys, new InMemoryTrustedDeviceStore(), time);
        var acceptTask = model.AcceptInvitationAsync(child.QrPayload, None);
        await parentKeys.Entered;

        model.Dispose();
        parentKeys.Release();
        await acceptTask;

        Assert.False(model.IsBusy);
        Assert.Equal(PairingFlowState.Failed, model.State);
        Assert.Equal(PairingErrorCodes.InvalidState, model.ErrorCode);
        Assert.Null(model.ResponseQrPayload);
    }

    [Fact]
    public async Task Child_Dispose_во_время_Confirm_переводит_в_Failed_без_результата()
    {
        var time = new MutableTimeProvider();
        using var childKeys = new FakePairingKeyStore();
        using var parentKeys = new FakePairingKeyStore();
        var saveStore = new BlockingSaveTrustedDeviceStore();
        using var child = new ChildPairingScreenModel(childKeys, new DeterministicEntropy(), saveStore, time);
        using var parent = new ParentPairingScreenModel(parentKeys, new InMemoryTrustedDeviceStore(), time);
        await child.CreateInvitationAsync(None);
        await parent.AcceptInvitationAsync(child.QrPayload, None);
        await child.AcceptResponseAsync(parent.ResponseQrPayload, None);
        Assert.Equal(PairingFlowState.AwaitingUserConfirmation, child.State);

        var confirmTask = child.ConfirmAsync(true, None);
        await saveStore.Entered;
        child.Dispose();
        saveStore.Release();
        await confirmTask;

        Assert.False(child.IsBusy);
        Assert.Equal(PairingFlowState.Failed, child.State);
        Assert.Equal(PairingErrorCodes.InvalidState, child.ErrorCode);
        Assert.Null(child.PairedDevice);
    }

    [Fact]
    public async Task Parent_Dispose_во_время_Confirm_переводит_в_Failed_без_результата()
    {
        var time = new MutableTimeProvider();
        using var childKeys = new FakePairingKeyStore();
        using var parentKeys = new FakePairingKeyStore();
        var saveStore = new BlockingSaveTrustedDeviceStore();
        using var child = new ChildPairingScreenModel(childKeys, new DeterministicEntropy(), new InMemoryTrustedDeviceStore(), time);
        using var parent = new ParentPairingScreenModel(parentKeys, saveStore, time);
        await child.CreateInvitationAsync(None);
        await parent.AcceptInvitationAsync(child.QrPayload, None);
        await child.AcceptResponseAsync(parent.ResponseQrPayload, None);
        Assert.Equal(PairingFlowState.AwaitingUserConfirmation, parent.State);

        var confirmTask = parent.ConfirmAsync(true, None);
        await saveStore.Entered;
        parent.Dispose();
        saveStore.Release();
        await confirmTask;

        Assert.False(parent.IsBusy);
        Assert.Equal(PairingFlowState.Failed, parent.State);
        Assert.Equal(PairingErrorCodes.InvalidState, parent.ErrorCode);
        Assert.Null(parent.PairedDevice);
    }
}
