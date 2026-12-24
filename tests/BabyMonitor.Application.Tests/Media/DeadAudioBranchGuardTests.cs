using System.Reflection;
using BabyMonitor.Application.Media;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// M18: недостижимая fast-fail ветка IsDeviceAudioFailure удалена вместе с предикатом.
/// </summary>
public sealed class DeadAudioBranchGuardTests
{
    [Fact]
    public void Координатор_не_содержит_недостижимый_предикат_IsDeviceAudioFailure()
    {
        var method = typeof(MonitoringMediaCoordinator).GetMethod(
            "IsDeviceAudioFailure",
            BindingFlags.Static | BindingFlags.NonPublic);
        Assert.Null(method);
    }
}
