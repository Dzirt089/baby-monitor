using BabyMonitor.Application.Media;
using BabyMonitor.Domain.Devices;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// Инварианты диагностики ИИ плача Parent (D14): допустимые состояния, диапазон вероятности,
/// подтверждение только при активном гейте и запрет диагностики ИИ для роли Child.
/// </summary>
public sealed class CryAiDiagnosticsTests
{
    [Theory]
    [InlineData(CryAiDiagnosticsState.Off)]
    [InlineData(CryAiDiagnosticsState.WarmingUp)]
    [InlineData(CryAiDiagnosticsState.Active)]
    [InlineData(CryAiDiagnosticsState.Unavailable)]
    public void Конструктор_принимает_все_состояния(CryAiDiagnosticsState state)
    {
        var diagnostics = new CryAiDiagnostics(state, null, cryConfirmed: false);

        Assert.Equal(state, diagnostics.State);
        Assert.Null(diagnostics.LastProbability);
        Assert.False(diagnostics.CryConfirmed);
    }

    [Fact]
    public void Конструктор_отклоняет_неизвестное_состояние()
    {
        var exception = Assert.Throws<ArgumentException>(
            () => new CryAiDiagnostics((CryAiDiagnosticsState)99, null, cryConfirmed: false));

        Assert.Equal("state", exception.ParamName);
    }

    [Theory]
    [InlineData(-0.01f)]
    [InlineData(1.01f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void Конструктор_отклоняет_вероятность_вне_диапазона(float probability)
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(
            () => new CryAiDiagnostics(CryAiDiagnosticsState.Active, probability, cryConfirmed: false));

        Assert.Equal("lastProbability", exception.ParamName);
    }

    [Theory]
    [InlineData(CryAiDiagnosticsState.Off)]
    [InlineData(CryAiDiagnosticsState.WarmingUp)]
    [InlineData(CryAiDiagnosticsState.Unavailable)]
    public void Подтверждение_плача_запрещено_при_неактивном_гейте(CryAiDiagnosticsState state)
    {
        var exception = Assert.Throws<ArgumentException>(
            () => new CryAiDiagnostics(state, null, cryConfirmed: true));

        Assert.Equal("cryConfirmed", exception.ParamName);
    }

    [Fact]
    public void Активный_гейт_допускает_подтверждение_и_вероятность()
    {
        var diagnostics = new CryAiDiagnostics(CryAiDiagnosticsState.Active, 0.87f, cryConfirmed: true);

        Assert.Equal(0.87f, diagnostics.LastProbability);
        Assert.True(diagnostics.CryConfirmed);
    }

    [Fact]
    public void Снимок_принимает_диагностику_ИИ_плача_для_Parent()
    {
        var diagnostics = new CryAiDiagnostics(CryAiDiagnosticsState.Active, 0.12f, cryConfirmed: false);

        var snapshot = new MediaSessionSnapshot(
            DeviceRole.Parent,
            MediaSessionState.MediaFlowing,
            cryAiDiagnostics: diagnostics);

        Assert.Same(diagnostics, snapshot.CryAiDiagnostics);
    }

    [Fact]
    public void Снимок_запрещает_диагностику_ИИ_плача_для_Child()
    {
        var diagnostics = new CryAiDiagnostics(CryAiDiagnosticsState.Off, null, cryConfirmed: false);

        var exception = Assert.Throws<ArgumentException>(
            () => new MediaSessionSnapshot(
                DeviceRole.Child,
                MediaSessionState.MediaFlowing,
                cryAiDiagnostics: diagnostics));

        Assert.Equal("cryAiDiagnostics", exception.ParamName);
    }

    [Fact]
    public void Снимок_без_диагностики_ИИ_плача_оставляет_поле_null()
    {
        var snapshot = new MediaSessionSnapshot(DeviceRole.Parent, MediaSessionState.MediaFlowing);

        Assert.Null(snapshot.CryAiDiagnostics);
    }
}
