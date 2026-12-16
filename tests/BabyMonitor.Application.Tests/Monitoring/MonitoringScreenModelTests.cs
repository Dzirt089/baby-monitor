using BabyMonitor.Application.Abstractions.Monitoring;
using BabyMonitor.Application.Media;
using BabyMonitor.Application.Monitoring;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;

namespace BabyMonitor.Application.Tests.Monitoring;

/// <summary>ViewModel экрана мониторинга с fake IForegroundSessionHost (без Android).</summary>
public sealed class MonitoringScreenModelTests
{
    private sealed class FakeHost : IForegroundSessionHost
    {
        public ForegroundSessionSnapshot? Current { get; set; }

        public event EventHandler<ForegroundSessionSnapshot>? SnapshotChanged;

        public Func<DeviceRole, CancellationToken, Task<Result<ForegroundSessionSnapshot>>>? StartHandler { get; set; }

        public Result<ForegroundSessionSnapshot> StartResult { get; set; } = Result<ForegroundSessionSnapshot>.Failure(
            new Error(ForegroundSessionErrorCodes.ServiceUnavailable, "Нет сервиса."));

        public Result<ForegroundSessionSnapshot> StopResult { get; set; } = Result<ForegroundSessionSnapshot>.Failure(
            new Error(ForegroundSessionErrorCodes.NotRunning, "Не запущено."));

        public Result<ForegroundSessionSnapshot> SnapshotResult { get; set; } = Result<ForegroundSessionSnapshot>.Failure(
            new Error(ForegroundSessionErrorCodes.NotRunning, "Не запущено."));

        public Result AcknowledgeResult { get; set; } = Result.Success();

        public Func<Task<Result>>? AcknowledgeHandler { get; set; }

        public int StartCalls { get; private set; }

        public int StopCalls { get; private set; }

        public int AcknowledgeCalls { get; private set; }

        public Task<Result<ForegroundSessionSnapshot>> StartAsync(DeviceRole role, CancellationToken cancellationToken)
        {
            StartCalls++;
            return StartHandler?.Invoke(role, cancellationToken) ?? Task.FromResult(StartResult);
        }

        public Task<Result<ForegroundSessionSnapshot>> StopAsync(CancellationToken cancellationToken)
        {
            StopCalls++;
            return Task.FromResult(StopResult);
        }

        public Task<Result<ForegroundSessionSnapshot>> GetSnapshotAsync(CancellationToken cancellationToken) =>
            Task.FromResult(SnapshotResult);

        public Task<Result> AcknowledgeParentAlarmAsync(CancellationToken cancellationToken)
        {
            AcknowledgeCalls++;
            if (AcknowledgeHandler is not null)
            {
                return AcknowledgeHandler();
            }

            return Task.FromResult(AcknowledgeResult);
        }

        public void Raise(ForegroundSessionSnapshot snapshot)
        {
            Current = snapshot;
            SnapshotChanged?.Invoke(this, snapshot);
        }
    }

    private static ForegroundSessionSnapshot Snapshot(DeviceRole role, MonitoringForegroundState state) =>
        new(role, state);

    [Fact]
    public async Task StartAsync_не_перетирает_более_новый_терминальный_снимок_устаревшим_результатом()
    {
        var host = new FakeHost();
        var failed = new ForegroundSessionSnapshot(
            DeviceRole.Child,
            MonitoringForegroundState.Failed,
            new Error("media.no_trusted_peer", "Сначала сопрягите два устройства через QR-код."));
        host.StartHandler = (_, _) =>
        {
            // Снимок Failed приходит, пока StartAsync ещё ждёт подтверждения Running.
            host.Raise(failed);
            return Task.FromResult(Result<ForegroundSessionSnapshot>.Success(
                Snapshot(DeviceRole.Child, MonitoringForegroundState.Running)));
        };

        using var model = new MonitoringScreenModel(host, DeviceRole.Child);
        await model.StartAsync(CancellationToken.None);

        Assert.Equal(MonitoringForegroundState.Failed, model.Snapshot!.State);
        Assert.Equal("media.no_trusted_peer", model.ErrorCode);
        Assert.Equal(failed.Error!.Message, model.ErrorMessage);
    }

    [Fact]
    public async Task Initialize_NotRunning_не_является_ошибкой()
    {
        var host = new FakeHost();
        using var model = new MonitoringScreenModel(host, DeviceRole.Child);

        await model.InitializeAsync(CancellationToken.None);

        Assert.True(model.IsInitialized);
        Assert.Null(model.ErrorCode);
        Assert.Null(model.Snapshot);
    }

    [Fact]
    public async Task Initialize_читает_текущий_snapshot_и_событие_обновляет_модель()
    {
        var host = new FakeHost { SnapshotResult = Result<ForegroundSessionSnapshot>.Success(Snapshot(DeviceRole.Child, MonitoringForegroundState.Running)) };
        using var model = new MonitoringScreenModel(host, DeviceRole.Child);

        await model.InitializeAsync(CancellationToken.None);
        Assert.Equal(MonitoringForegroundState.Running, model.Snapshot!.State);

        host.Raise(Snapshot(DeviceRole.Child, MonitoringForegroundState.Stopped));
        Assert.Equal(MonitoringForegroundState.Stopped, model.Snapshot!.State);
    }

    [Fact]
    public async Task Role_mismatch_блокирует_старт_и_помечается()
    {
        var host = new FakeHost { SnapshotResult = Result<ForegroundSessionSnapshot>.Success(Snapshot(DeviceRole.Parent, MonitoringForegroundState.Running)) };
        using var model = new MonitoringScreenModel(host, DeviceRole.Child);
        await model.InitializeAsync(CancellationToken.None);

        Assert.True(model.IsRoleMismatch);
        await model.StartAsync(CancellationToken.None);
        Assert.Equal(0, host.StartCalls);
    }

    [Fact]
    public async Task Start_успех_применяет_snapshot_и_снимает_ошибку()
    {
        var host = new FakeHost
        {
            StartResult = Result<ForegroundSessionSnapshot>.Success(Snapshot(DeviceRole.Child, MonitoringForegroundState.Running))
        };
        using var model = new MonitoringScreenModel(host, DeviceRole.Child);
        await model.InitializeAsync(CancellationToken.None);

        await model.StartAsync(CancellationToken.None);

        Assert.Equal(MonitoringForegroundState.Running, model.Snapshot!.State);
        Assert.Null(model.ErrorCode);
        Assert.Equal(1, host.StartCalls);
    }

    [Fact]
    public async Task Start_ошибка_показывает_код_и_сообщение()
    {
        var host = new FakeHost
        {
            StartResult = Result<ForegroundSessionSnapshot>.Failure(
                new Error(ForegroundSessionErrorCodes.NotificationPermissionDenied, "Нет уведомлений."))
        };
        using var model = new MonitoringScreenModel(host, DeviceRole.Parent);
        await model.InitializeAsync(CancellationToken.None);

        await model.StartAsync(CancellationToken.None);

        Assert.Equal(ForegroundSessionErrorCodes.NotificationPermissionDenied, model.ErrorCode);
        Assert.Equal("Нет уведомлений.", model.ErrorMessage);
    }

    [Fact]
    public async Task Stop_NotRunning_не_является_ошибкой()
    {
        var host = new FakeHost();
        using var model = new MonitoringScreenModel(host, DeviceRole.Parent);
        await model.InitializeAsync(CancellationToken.None);

        await model.StopAsync(CancellationToken.None);

        Assert.Null(model.ErrorCode);
    }

    [Fact]
    public async Task Двойной_Start_во_время_busy_не_дублируется()
    {
        var gate = new TaskCompletionSource<Result<ForegroundSessionSnapshot>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var host = new GatedHost(gate);
        using var model = new MonitoringScreenModel(host, DeviceRole.Child);
        await model.InitializeAsync(CancellationToken.None);

        var first = model.StartAsync(CancellationToken.None);
        var second = model.StartAsync(CancellationToken.None);
        gate.SetResult(Result<ForegroundSessionSnapshot>.Success(Snapshot(DeviceRole.Child, MonitoringForegroundState.Running)));
        await first;
        await second;

        Assert.Equal(1, host.StartCalls);
    }

    private static ForegroundSessionSnapshot ParentAlarmSnapshot(bool acknowledged = false) =>
        new(
            DeviceRole.Parent,
            MonitoringForegroundState.Running,
            media: new MediaSessionSnapshot(
                DeviceRole.Parent,
                MediaSessionState.Degraded,
                parentAlarmActive: true),
            parentAlarmAcknowledged: acknowledged);

    [Fact]
    public async Task Acknowledge_успех_вызывает_host_для_активной_тревоги_Parent()
    {
        var host = new FakeHost
        {
            SnapshotResult = Result<ForegroundSessionSnapshot>.Success(ParentAlarmSnapshot())
        };
        using var model = new MonitoringScreenModel(host, DeviceRole.Parent);
        await model.InitializeAsync(CancellationToken.None);
        Assert.Equal(ParentAlarmSnapshot(), model.Snapshot);

        await model.AcknowledgeParentAlarmAsync(CancellationToken.None);

        Assert.Equal(1, host.AcknowledgeCalls);
        Assert.Null(model.ErrorCode);
        Assert.False(model.IsBusy);
    }

    [Fact]
    public async Task Acknowledge_ошибка_хост_устанавливает_код_и_сообщение()
    {
        var host = new FakeHost
        {
            SnapshotResult = Result<ForegroundSessionSnapshot>.Success(ParentAlarmSnapshot()),
            AcknowledgeResult = Result.Failure(new Error(
                ForegroundSessionErrorCodes.ServiceUnavailable,
                "Сервис недоступен."))
        };
        using var model = new MonitoringScreenModel(host, DeviceRole.Parent);
        await model.InitializeAsync(CancellationToken.None);

        await model.AcknowledgeParentAlarmAsync(CancellationToken.None);

        Assert.Equal(1, host.AcknowledgeCalls);
        Assert.Equal(ForegroundSessionErrorCodes.ServiceUnavailable, model.ErrorCode);
        Assert.Equal("Сервис недоступен.", model.ErrorMessage);
    }

    [Fact]
    public async Task Acknowledge_для_Child_запрещён()
    {
        var host = new FakeHost
        {
            SnapshotResult = Result<ForegroundSessionSnapshot>.Success(Snapshot(DeviceRole.Child, MonitoringForegroundState.Running))
        };
        using var model = new MonitoringScreenModel(host, DeviceRole.Child);
        await model.InitializeAsync(CancellationToken.None);

        await model.AcknowledgeParentAlarmAsync(CancellationToken.None);

        Assert.Equal(0, host.AcknowledgeCalls);
    }

    [Fact]
    public async Task Acknowledge_до_инициализации_не_вызывается()
    {
        var host = new FakeHost();
        using var model = new MonitoringScreenModel(host, DeviceRole.Parent);

        await model.AcknowledgeParentAlarmAsync(CancellationToken.None);

        Assert.Equal(0, host.AcknowledgeCalls);
    }

    [Fact]
    public async Task Acknowledge_без_активной_тревоги_не_вызывается()
    {
        var host = new FakeHost
        {
            SnapshotResult = Result<ForegroundSessionSnapshot>.Success(Snapshot(DeviceRole.Parent, MonitoringForegroundState.Running))
        };
        using var model = new MonitoringScreenModel(host, DeviceRole.Parent);
        await model.InitializeAsync(CancellationToken.None);

        await model.AcknowledgeParentAlarmAsync(CancellationToken.None);

        Assert.Equal(0, host.AcknowledgeCalls);
    }

    [Fact]
    public async Task Acknowledge_повторный_вызов_идемпотентен_и_блокируется_на_busy()
    {
        var gate = new TaskCompletionSource<Result>(TaskCreationOptions.RunContinuationsAsynchronously);
        var host = new FakeHost
        {
            SnapshotResult = Result<ForegroundSessionSnapshot>.Success(ParentAlarmSnapshot()),
            AcknowledgeHandler = () => gate.Task
        };
        using var model = new MonitoringScreenModel(host, DeviceRole.Parent);
        await model.InitializeAsync(CancellationToken.None);

        var first = model.AcknowledgeParentAlarmAsync(CancellationToken.None);
        Assert.True(model.IsBusy);
        var second = model.AcknowledgeParentAlarmAsync(CancellationToken.None);
        gate.SetResult(Result.Success());
        await first;
        await second;

        Assert.Equal(1, host.AcknowledgeCalls);
        Assert.False(model.IsBusy);
    }

    [Fact]
    public async Task Acknowledge_после_Dispose_не_вызывается()
    {
        var host = new FakeHost
        {
            SnapshotResult = Result<ForegroundSessionSnapshot>.Success(ParentAlarmSnapshot())
        };
        using var model = new MonitoringScreenModel(host, DeviceRole.Parent);
        await model.InitializeAsync(CancellationToken.None);
        model.Dispose();

        await model.AcknowledgeParentAlarmAsync(CancellationToken.None);

        Assert.Equal(0, host.AcknowledgeCalls);
    }

    [Fact]
    public void Dispose_отписывается_от_host()
    {
        var host = new FakeHost();
        var model = new MonitoringScreenModel(host, DeviceRole.Child);
        var raised = 0;
        model.Changed += (_, _) => raised++;
        model.Dispose();
        var before = raised;

        host.Raise(Snapshot(DeviceRole.Child, MonitoringForegroundState.Running));

        Assert.Equal(before, raised);
    }

    [Fact]
    public async Task Acknowledge_успех_локально_подтверждает_тревогу_и_событие_Changed_уведомляет()
    {
        var host = new FakeHost
        {
            SnapshotResult = Result<ForegroundSessionSnapshot>.Success(ParentAlarmSnapshot())
        };
        using var model = new MonitoringScreenModel(host, DeviceRole.Parent);
        await model.InitializeAsync(CancellationToken.None);
        var changed = 0;
        model.Changed += (_, _) => changed++;

        await model.AcknowledgeParentAlarmAsync(CancellationToken.None);

        Assert.Equal(1, host.AcknowledgeCalls);
        Assert.True(model.Snapshot!.ParentAlarmAcknowledged);
        Assert.Null(model.ErrorCode);
        Assert.False(model.IsBusy);
        Assert.True(changed > 0);
    }

    [Fact]
    public async Task Acknowledge_ошибка_не_меняет_снимок()
    {
        var host = new FakeHost
        {
            SnapshotResult = Result<ForegroundSessionSnapshot>.Success(ParentAlarmSnapshot()),
            AcknowledgeResult = Result.Failure(new Error(
                ForegroundSessionErrorCodes.ServiceUnavailable,
                "Сервис недоступен."))
        };
        using var model = new MonitoringScreenModel(host, DeviceRole.Parent);
        await model.InitializeAsync(CancellationToken.None);

        await model.AcknowledgeParentAlarmAsync(CancellationToken.None);

        Assert.Equal(1, host.AcknowledgeCalls);
        Assert.Equal(ParentAlarmSnapshot(), model.Snapshot);
        Assert.Equal(ForegroundSessionErrorCodes.ServiceUnavailable, model.ErrorCode);
        Assert.Equal("Сервис недоступен.", model.ErrorMessage);
    }

    [Fact]
    public async Task Acknowledge_успех_не_перетирает_более_новый_терминальный_снимок()
    {
        var gate = new TaskCompletionSource<Result>(TaskCreationOptions.RunContinuationsAsynchronously);
        var host = new FakeHost
        {
            SnapshotResult = Result<ForegroundSessionSnapshot>.Success(ParentAlarmSnapshot())
        };
        host.AcknowledgeHandler = () =>
        {
            // Пока ack ждёт, сервис публикует терминальный снимок Stopped.
            host.Raise(new ForegroundSessionSnapshot(
                DeviceRole.Parent,
                MonitoringForegroundState.Stopped,
                media: new MediaSessionSnapshot(
                    DeviceRole.Parent,
                    MediaSessionState.Stopped)));
            return gate.Task;
        };
        using var model = new MonitoringScreenModel(host, DeviceRole.Parent);
        await model.InitializeAsync(CancellationToken.None);

        var ack = model.AcknowledgeParentAlarmAsync(CancellationToken.None);
        gate.SetResult(Result.Success());
        await ack;

        Assert.Equal(1, host.AcknowledgeCalls);
        Assert.Equal(MonitoringForegroundState.Stopped, model.Snapshot!.State);
        Assert.False(model.Snapshot.ParentAlarmAcknowledged);
    }

    private sealed class GatedHost : IForegroundSessionHost
    {
        private readonly TaskCompletionSource<Result<ForegroundSessionSnapshot>> _gate;

        public GatedHost(TaskCompletionSource<Result<ForegroundSessionSnapshot>> gate) => _gate = gate;

        public ForegroundSessionSnapshot? Current => null;

        public event EventHandler<ForegroundSessionSnapshot>? SnapshotChanged
        {
            add { }
            remove { }
        }

        public int StartCalls { get; private set; }

        public Task<Result<ForegroundSessionSnapshot>> StartAsync(DeviceRole role, CancellationToken cancellationToken)
        {
            StartCalls++;
            return _gate.Task;
        }

        public Task<Result<ForegroundSessionSnapshot>> StopAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Result<ForegroundSessionSnapshot>.Failure(
                new Error(ForegroundSessionErrorCodes.NotRunning, "Не запущено.")));

        public Task<Result<ForegroundSessionSnapshot>> GetSnapshotAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Result<ForegroundSessionSnapshot>.Failure(
                new Error(ForegroundSessionErrorCodes.NotRunning, "Не запущено.")));

        public Task<Result> AcknowledgeParentAlarmAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success());
    }
}
