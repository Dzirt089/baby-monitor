using BabyMonitor.Application.Media;
using BabyMonitor.Application.Pairing;
using BabyMonitor.Application.Tests.Pairing;
using BabyMonitor.Domain.Devices;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// Тесты селектора доверенного устройства для media-сеанса (F41 Task 22): 0 подходящих — ошибка
/// <see cref="MediaSessionErrorCodes.NoTrustedPeer"/>, несколько для одной роли —
/// <see cref="MediaSessionErrorCodes.MultipleTrustedPeers"/>, ровно один — успех; порядок и время
/// сопряжения на выбор не влияют.
/// </summary>
public sealed class TrustedPeerSelectorTests
{
    [Fact]
    public void Нет_подходящих_устройств_возвращает_NoTrustedPeer()
    {
        var result = TrustedPeerSelector.Select([], DeviceRole.Parent);

        Assert.False(result.IsSuccess);
        Assert.Equal(MediaSessionErrorCodes.NoTrustedPeer, result.Error!.Code);
    }

    [Fact]
    public void Устройства_другой_роли_не_считаются_и_дают_NoTrustedPeer()
    {
        using var seed = new DeviceSeed();
        PairedDevice[] devices = [seed.Create(DeviceRole.Child, new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero))];

        var result = TrustedPeerSelector.Select(devices, DeviceRole.Parent);

        Assert.False(result.IsSuccess);
        Assert.Equal(MediaSessionErrorCodes.NoTrustedPeer, result.Error!.Code);
    }

    [Fact]
    public void Одно_подходящее_устройство_возвращает_его()
    {
        using var seed = new DeviceSeed();
        var device = seed.Create(DeviceRole.Parent, new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));

        var result = TrustedPeerSelector.Select([device], DeviceRole.Parent);

        Assert.True(result.IsSuccess);
        Assert.Same(device, result.Value);
    }

    [Fact]
    public void Два_устройства_для_одной_роли_возвращают_MultipleTrustedPeers()
    {
        using var seed = new DeviceSeed();
        PairedDevice[] devices =
        [
            seed.Create(DeviceRole.Parent, new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero)),
            seed.Create(DeviceRole.Parent, new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero)),
        ];

        var result = TrustedPeerSelector.Select(devices, DeviceRole.Parent);

        Assert.False(result.IsSuccess);
        Assert.Equal(MediaSessionErrorCodes.MultipleTrustedPeers, result.Error!.Code);
    }

    [Fact]
    public void Два_устройства_разных_ролей_дают_успех_для_каждой_роли()
    {
        using var seed = new DeviceSeed();
        var forChild = seed.Create(DeviceRole.Child, new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        var forParent = seed.Create(DeviceRole.Parent, new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero));
        PairedDevice[] devices = [forChild, forParent];

        var childResult = TrustedPeerSelector.Select(devices, DeviceRole.Child);
        var parentResult = TrustedPeerSelector.Select(devices, DeviceRole.Parent);

        Assert.True(childResult.IsSuccess);
        Assert.Same(forChild, childResult.Value);
        Assert.True(parentResult.IsSuccess);
        Assert.Same(forParent, parentResult.Value);
    }

    [Fact]
    public void Порядок_в_списке_не_влияет_на_результат_для_одной_роли()
    {
        using var seed = new DeviceSeed();
        var older = seed.Create(DeviceRole.Child, new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        var newer = seed.Create(DeviceRole.Child, new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero));

        var result = TrustedPeerSelector.Select([newer, older], DeviceRole.Child);

        Assert.False(result.IsSuccess);
        Assert.Equal(MediaSessionErrorCodes.MultipleTrustedPeers, result.Error!.Code);
    }

    [Fact]
    public void PairedAt_не_влияет_на_выбор_при_одном_устройстве()
    {
        using var seed = new DeviceSeed();
        var device = seed.Create(DeviceRole.Parent, new DateTimeOffset(2026, 12, 15, 23, 59, 59, TimeSpan.Zero));

        var result = TrustedPeerSelector.Select([device], DeviceRole.Parent);

        Assert.True(result.IsSuccess);
        Assert.Same(device, result.Value);
    }

    [Fact]
    public void Null_список_устройств_отклоняется()
    {
        Assert.Throws<ArgumentNullException>(
            () => TrustedPeerSelector.Select(null!, DeviceRole.Parent));
    }

    [Theory]
    [InlineData(DeviceRole.Unknown)]
    public void Некорректная_роль_отклоняется(DeviceRole role)
    {
        Assert.Throws<ArgumentException>(() => TrustedPeerSelector.Select([], role));
    }

    private sealed class DeviceSeed : IDisposable
    {
        private readonly List<FakePairingKeyStore> _keys = [];

        public PairedDevice Create(DeviceRole localRole, DateTimeOffset pairedAt)
        {
            var keys = new FakePairingKeyStore();
            _keys.Add(keys);
            return new PairedDevice(keys.Identity, localRole, pairedAt);
        }

        public void Dispose()
        {
            foreach (var keys in _keys)
            {
                keys.Dispose();
            }
        }
    }
}
