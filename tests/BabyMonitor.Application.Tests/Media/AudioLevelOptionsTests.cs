using BabyMonitor.Application.Media;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// Контракт настроек детектора громкости: значения по умолчанию (вход −30 dBFS, выход −38 dBFS,
/// attack 3, hold 75), отказ на NaN/бесконечности/пороге выше 0 dBFS, на неположительном attack
/// и отрицательном hold, а также сохранение переданных значений.
/// </summary>
public sealed class AudioLevelOptionsTests
{
    [Fact]
    public void По_умолчанию_порог_минус_30_выход_минус_38_attack_3_hold_75()
    {
        var options = new AudioLevelOptions();

        Assert.Equal(-30d, options.LoudThresholdDb);
        Assert.Equal(-38d, options.QuietThresholdDb);
        Assert.Equal(3, options.AttackFrames);
        Assert.Equal(75, options.HoldFrames);
    }

    [Fact]
    public void Порог_равный_нулю_dBFS_допустим()
    {
        var options = new AudioLevelOptions(loudThresholdDb: 0d, quietThresholdDb: -8d);

        Assert.Equal(0d, options.LoudThresholdDb);
        Assert.Equal(-8d, options.QuietThresholdDb);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(0.001d)]
    [InlineData(1d)]
    public void Некорректный_порог_бросает_ArgumentOutOfRangeException_с_ParamName_loudThresholdDb(double loudThresholdDb)
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(
            () => new AudioLevelOptions(loudThresholdDb: loudThresholdDb));

        Assert.Equal("loudThresholdDb", exception.ParamName);
    }

    [Theory]
    [InlineData(-30d)]
    [InlineData(-29d)]
    [InlineData(0d)]
    public void Порог_выхода_не_ниже_порога_входа_бросает_ArgumentOutOfRangeException(double quietThresholdDb)
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(
            () => new AudioLevelOptions(quietThresholdDb: quietThresholdDb));

        Assert.Equal("quietThresholdDb", exception.ParamName);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(double.PositiveInfinity)]
    public void Не_конечный_порог_выхода_бросает_ArgumentOutOfRangeException(double quietThresholdDb)
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(
            () => new AudioLevelOptions(quietThresholdDb: quietThresholdDb));

        Assert.Equal("quietThresholdDb", exception.ParamName);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-100)]
    public void Неположительный_attackFrames_бросает_ArgumentOutOfRangeException_с_ParamName_attackFrames(int attackFrames)
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(
            () => new AudioLevelOptions(attackFrames: attackFrames));

        Assert.Equal("attackFrames", exception.ParamName);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(-100)]
    public void Отрицательный_holdFrames_бросает_ArgumentOutOfRangeException_с_ParamName_holdFrames(int holdFrames)
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(
            () => new AudioLevelOptions(holdFrames: holdFrames));

        Assert.Equal("holdFrames", exception.ParamName);
    }

    [Fact]
    public void holdFrames_равный_нулю_допустим()
    {
        var options = new AudioLevelOptions(holdFrames: 0);

        Assert.Equal(0, options.HoldFrames);
    }

    [Fact]
    public void Кастомные_значения_сохраняются()
    {
        var options = new AudioLevelOptions(
            loudThresholdDb: -45.5d,
            quietThresholdDb: -52d,
            attackFrames: 5,
            holdFrames: 12);

        Assert.Equal(-45.5d, options.LoudThresholdDb);
        Assert.Equal(-52d, options.QuietThresholdDb);
        Assert.Equal(5, options.AttackFrames);
        Assert.Equal(12, options.HoldFrames);
    }
}
