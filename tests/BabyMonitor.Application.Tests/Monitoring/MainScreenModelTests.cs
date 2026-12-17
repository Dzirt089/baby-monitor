using BabyMonitor.Application.Abstractions.Monitoring;
using BabyMonitor.Application.Monitoring;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;

namespace BabyMonitor.Application.Tests.Monitoring;

/// <summary>Модель главного экрана с fake IForegroundSessionHost: возврат в активную сессию (F20).</summary>
public sealed class MainScreenModelTests
{
    private sealed class FakeHost : IForegroundSessionHost
    {
        public ForegroundSessionSnapshot? Current { get; set; }

        public event EventHandler<ForegroundSessionSnapshot>? SnapshotChanged
        {
            add { }
            remove { }
        }

        public Result<ForegroundSessionSnapshot> SnapshotResult { get; set; } = Result<ForegroundSessionSnapshot>.Failure(
            new Error(ForegroundSessionErrorCodes.NotRunning, "Не запущено."));

        public int SnapshotCalls { get; private set; }

        public Task<Result<ForegroundSessionSnapshot>> GetSnapshotAsync(CancellationToken cancellationToken)
        {
            SnapshotCalls++;
            return Task.FromResult(SnapshotResult);
        }

        public Task<Result<ForegroundSessionSnapshot>> StartAsync(DeviceRole role, CancellationToken cancellationToken) =>
            Task.FromResult(Result<ForegroundSessionSnapshot>.Failure(
                new Error(ForegroundSessionErrorCodes.ServiceUnavailable, "Нет сервиса.")));

        public Task<Result<ForegroundSessionSnapshot>> StopAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Result<ForegroundSessionSnapshot>.Failure(
                new Error(ForegroundSessionErrorCodes.NotRunning, "Не запущено.")));

        public Task<Result> AcknowledgeParentAlarmAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success());
    }

    private static ForegroundSessionSnapshot Snapshot(DeviceRole role, MonitoringForegroundState state) =>
        new(role, state);

    [Fact]
    public async Task Активная_сессия_Parent_Running_включает_баннер_и_роль_Parent()
    {
        var host = new FakeHost
        {
            SnapshotResult = Result<ForegroundSessionSnapshot>.Success(
                Snapshot(DeviceRole.Parent, MonitoringForegroundState.Running))
        };
        using var model = new MainScreenModel(host);

        await model.RefreshAsync(CancellationToken.None);

        Assert.True(model.HasActiveSession);
        Assert.Equal(DeviceRole.Parent, model.ActiveRole);
    }

    [Fact]
    public async Task Активная_сессия_Child_Start_включает_баннер_и_роль_Child()
    {
        var host = new FakeHost
        {
            SnapshotResult = Result<ForegroundSessionSnapshot>.Success(
                Snapshot(DeviceRole.Child, MonitoringForegroundState.Starting))
        };
        using var model = new MainScreenModel(host);

        await model.RefreshAsync(CancellationToken.None);

        Assert.True(model.HasActiveSession);
        Assert.Equal(DeviceRole.Child, model.ActiveRole);
    }

    [Fact]
    public async Task Терминальный_Stopped_не_показывает_баннер()
    {
        var host = new FakeHost
        {
            SnapshotResult = Result<ForegroundSessionSnapshot>.Success(
                Snapshot(DeviceRole.Parent, MonitoringForegroundState.Stopped))
        };
        using var model = new MainScreenModel(host);

        await model.RefreshAsync(CancellationToken.None);

        Assert.False(model.HasActiveSession);
        Assert.Null(model.ActiveRole);
    }

    [Fact]
    public async Task Терминальный_Failed_не_показывает_баннер()
    {
        var host = new FakeHost
        {
            SnapshotResult = Result<ForegroundSessionSnapshot>.Success(new ForegroundSessionSnapshot(
                DeviceRole.Child,
                MonitoringForegroundState.Failed,
                new Error("media.no_trusted_peer", "Сначала сопрягите два устройства через QR-код.")))
        };
        using var model = new MainScreenModel(host);

        await model.RefreshAsync(CancellationToken.None);

        Assert.False(model.HasActiveSession);
        Assert.Null(model.ActiveRole);
    }

    [Fact]
    public async Task NotRunning_не_ошибка_и_не_показывает_баннер()
    {
        var host = new FakeHost();
        using var model = new MainScreenModel(host);

        await model.RefreshAsync(CancellationToken.None);

        Assert.False(model.HasActiveSession);
        Assert.Null(model.ActiveRole);
    }

    [Fact]
    public async Task Ошибка_host_не_показывает_баннер()
    {
        var host = new FakeHost
        {
            SnapshotResult = Result<ForegroundSessionSnapshot>.Failure(
                new Error(ForegroundSessionErrorCodes.ServiceUnavailable, "Сервис недоступен."))
        };
        using var model = new MainScreenModel(host);

        await model.RefreshAsync(CancellationToken.None);

        Assert.False(model.HasActiveSession);
        Assert.Null(model.ActiveRole);
    }

    [Fact]
    public async Task Changed_поднимается_при_Refresh()
    {
        var host = new FakeHost();
        using var model = new MainScreenModel(host);
        var changed = 0;
        model.Changed += (_, _) => changed++;

        await model.RefreshAsync(CancellationToken.None);

        Assert.True(changed > 0);
    }

    [Fact]
    public async Task Активная_сессия_пропадает_после_Refresh_с_терминальным_снимком()
    {
        var host = new FakeHost
        {
            SnapshotResult = Result<ForegroundSessionSnapshot>.Success(
                Snapshot(DeviceRole.Parent, MonitoringForegroundState.Running))
        };
        using var model = new MainScreenModel(host);
        await model.RefreshAsync(CancellationToken.None);
        Assert.True(model.HasActiveSession);

        host.SnapshotResult = Result<ForegroundSessionSnapshot>.Success(
            Snapshot(DeviceRole.Parent, MonitoringForegroundState.Stopped));
        await model.RefreshAsync(CancellationToken.None);

        Assert.False(model.HasActiveSession);
        Assert.Null(model.ActiveRole);
    }

    [Fact]
    public async Task Refresh_после_Dispose_не_обращается_к_host()
    {
        var host = new FakeHost();
        var model = new MainScreenModel(host);
        model.Dispose();

        await model.RefreshAsync(CancellationToken.None);

        Assert.Equal(0, host.SnapshotCalls);
    }
}
