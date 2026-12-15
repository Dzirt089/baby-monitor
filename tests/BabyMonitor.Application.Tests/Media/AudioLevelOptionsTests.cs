using BabyMonitor.Application.Media;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// Контракт настроек детектора громкости: значения по умолчанию (порог −30 dBFS, attack 3,
/// hold 75), отказ на NaN/пороге выше 0 dBFS, на неположительном attack и отрицательном hold,
/// а также сохранение переданных значений.
/// </summary>
public sealed class AudioLevelOptionsTests
{
    [Fact]
    public void По_умолчанию_порог_минус_30_dBFS_attack_3_hold_75()
    {
        var options = new AudioLevelOptions();

        Assert.Equal(-30d, options.LoudThresholdDb);
        Assert.Equal(3, options.AttackFrames);
        Assert.Equal(75, options.HoldFrames);
    }

    [Fact]
    public void Порог_равный_нулю_dBFS_допустим()
    {
        var options = new AudioLevelOptions(loudThresholdDb: 0d);

        Assert.Equal(0d, options.LoudThresholdDb);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(0.001d)]
    [InlineData(1d)]
    public void Некорректный_порог_бросает_ArgumentOutOfRangeException_с_ParamName_loudThresholdDb(double loudThresholdDb)
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(
            () => new AudioLevelOptions(loudThresholdDb: loudThresholdDb));

        Assert.Equal("loudThresholdDb", exception.ParamName);
    }

    [Fact]
    public void Отрицательная_бесконечность_как_порог_допустима()
    {
        // Валидация проверяет только NaN и > 0: −∞ не бросает, это фиксируем как фактический контракт.
        var options = new AudioLevelOptions(loudThresholdDb: double.NegativeInfinity);

        Assert.Equal(double.NegativeInfinity, options.LoudThresholdDb);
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
        var options = new AudioLevelOptions(loudThresholdDb: -45.5d, attackFrames: 5, holdFrames: 12);

        Assert.Equal(-45.5d, options.LoudThresholdDb);
        Assert.Equal(5, options.AttackFrames);
        Assert.Equal(12, options.HoldFrames);
    }
}
