using BabyMonitor.Application.Abstractions.Security;
using BabyMonitor.Application.Pairing;
using BabyMonitor.Application.Results;

namespace BabyMonitor.Application.Tests.Pairing;

/// <summary>
/// P12: при ошибке или исключении keyStore во время создания pairing-сессии транскрипты
/// зануляются, а эфемерный ключ освобождается (try/finally на всех путях выхода).
/// </summary>
public sealed class PairingKeyStoreFailureTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    private sealed class CapturingSignKeyStore : IPairingKeyStore, IDisposable
    {
        private readonly FakePairingKeyStore _inner = new();
        private readonly bool _throwOnSign;

        public CapturingSignKeyStore(bool throwOnSign)
        {
            _throwOnSign = throwOnSign;
        }

        public byte[]? SignedData { get; private set; }

        public Task<Result<DeviceIdentityPublicKey>> GetOrCreateIdentityAsync(CancellationToken cancellationToken) =>
            _inner.GetOrCreateIdentityAsync(cancellationToken);

        public Task<Result<byte[]>> SignAsync(byte[] data, CancellationToken cancellationToken)
        {
            SignedData = data;
            if (_throwOnSign)
            {
                throw new InvalidOperationException("Keystore sign failed.");
            }

            return Task.FromResult(Result<byte[]>.Failure(
                new Error(PairingErrorCodes.KeystoreUnavailable, "Android Keystore недоступен.")));
        }

        public void Dispose() => _inner.Dispose();
    }

    private static void AssertZeroed(byte[]? data)
    {
        Assert.NotNull(data);
        Assert.NotEmpty(data);
        Assert.All(data!, value => Assert.Equal(0, value));
    }

    [Fact]
    public async Task Child_CreateAsync_при_отказе_SignAsync_зануляет_транскрипт()
    {
        using var keys = new CapturingSignKeyStore(throwOnSign: false);
        var result = await ChildPairingSession.CreateAsync(
            keys,
            new DeterministicEntropy(),
            new MutableTimeProvider(),
            None);

        Assert.False(result.IsSuccess);
        Assert.Equal(PairingErrorCodes.KeystoreUnavailable, result.Error!.Code);
        AssertZeroed(keys.SignedData);
    }

    [Fact]
    public async Task Child_CreateAsync_при_исключении_SignAsync_зануляет_транскрипт()
    {
        using var keys = new CapturingSignKeyStore(throwOnSign: true);

        await Assert.ThrowsAsync<InvalidOperationException>(() => ChildPairingSession.CreateAsync(
            keys,
            new DeterministicEntropy(),
            new MutableTimeProvider(),
            None));

        AssertZeroed(keys.SignedData);
    }

    [Fact]
    public async Task Parent_AcceptAsync_при_отказе_SignAsync_зануляет_транскрипт()
    {
        var time = new MutableTimeProvider();
        using var childKeys = new FakePairingKeyStore();
        using var child = (await ChildPairingSession.CreateAsync(
            childKeys,
            new DeterministicEntropy(),
            time,
            None)).Value;
        using var parentKeys = new CapturingSignKeyStore(throwOnSign: false);

        var result = await ParentPairingSession.AcceptAsync(child.QrPayload, parentKeys, time, None);

        Assert.False(result.IsSuccess);
        Assert.Equal(PairingErrorCodes.KeystoreUnavailable, result.Error!.Code);
        AssertZeroed(parentKeys.SignedData);
    }

    [Fact]
    public async Task Parent_AcceptAsync_при_исключении_SignAsync_зануляет_транскрипт()
    {
        var time = new MutableTimeProvider();
        using var childKeys = new FakePairingKeyStore();
        using var child = (await ChildPairingSession.CreateAsync(
            childKeys,
            new DeterministicEntropy(),
            time,
            None)).Value;
        using var parentKeys = new CapturingSignKeyStore(throwOnSign: true);

        await Assert.ThrowsAsync<InvalidOperationException>(() => ParentPairingSession.AcceptAsync(
            child.QrPayload,
            parentKeys,
            time,
            None));

        AssertZeroed(parentKeys.SignedData);
    }
}
