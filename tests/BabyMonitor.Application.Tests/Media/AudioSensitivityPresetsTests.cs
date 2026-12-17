using BabyMonitor.Application.Media;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// Контракт пресетов чувствительности D13: пороги входа −24/−27/−30/−33/−36 dBFS,
/// порог выхода на 8 дБ ниже, проброс autoCalibrate и отказ на неизвестном пресете.
/// </summary>
public sealed class AudioSensitivityPresetsTests
{
    [Theory]
    [InlineData(AudioSensitivityPreset.VeryLow, -24d)]
    [InlineData(AudioSensitivityPreset.Low, -27d)]
    [InlineData(AudioSensitivityPreset.Normal, -30d)]
    [InlineData(AudioSensitivityPreset.High, -33d)]
    [InlineData(AudioSensitivityPreset.VeryHigh, -36d)]
    public void Пресет_даёт_ожидаемый_порог_входа(AudioSensitivityPreset preset, double expectedLoudDb)
    {
        Assert.Equal(expectedLoudDb, AudioSensitivityPresets.GetLoudThresholdDb(preset));
    }

    [Theory]
    [InlineData(AudioSensitivityPreset.VeryLow)]
    [InlineData(AudioSensitivityPreset.Low)]
    [InlineData(AudioSensitivityPreset.Normal)]
    [InlineData(AudioSensitivityPreset.High)]
    [InlineData(AudioSensitivityPreset.VeryHigh)]
    public void Порог_выхода_на_8_дБ_ниже_порога_входа(AudioSensitivityPreset preset)
    {
        var options = AudioSensitivityPresets.CreateOptions(preset, autoCalibrate: false);

        Assert.Equal(AudioSensitivityPresets.GetLoudThresholdDb(preset), options.LoudThresholdDb);
        Assert.Equal(options.LoudThresholdDb - 8d, options.QuietThresholdDb);
        Assert.Equal(AudioLevelOptions.DefaultAttackFrames, options.AttackFrames);
        Assert.Equal(AudioLevelOptions.DefaultHoldFrames, options.HoldFrames);
        Assert.Equal(12d, options.NoiseFloorMarginDb);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CreateOptions_пробрасывает_autoCalibrate(bool autoCalibrate)
    {
        var options = AudioSensitivityPresets.CreateOptions(AudioSensitivityPreset.Normal, autoCalibrate);

        Assert.Equal(autoCalibrate, options.AutoCalibrate);
    }

    [Fact]
    public void Пресет_с_автокалибровкой_включает_её_и_маржу_12_дБ()
    {
        var options = AudioSensitivityPresets.CreateOptions(AudioSensitivityPreset.Normal, autoCalibrate: true);

        Assert.True(options.AutoCalibrate);
        Assert.Equal(12d, options.NoiseFloorMarginDb);
        Assert.Equal(AudioLevelOptions.DefaultAttackFrames, options.AttackFrames);
    }

    [Fact]
    public void Неизвестный_пресет_бросает_ArgumentOutOfRangeException()
    {
        var loudException = Assert.Throws<ArgumentOutOfRangeException>(
            () => AudioSensitivityPresets.GetLoudThresholdDb((AudioSensitivityPreset)42));
        Assert.Equal("preset", loudException.ParamName);

        var optionsException = Assert.Throws<ArgumentOutOfRangeException>(
            () => AudioSensitivityPresets.CreateOptions((AudioSensitivityPreset)(-1), autoCalibrate: true));
        Assert.Equal("preset", optionsException.ParamName);
    }

    [Theory]
    [InlineData(AudioSensitivityPreset.VeryLow, 0.75d, 0.55d)]
    [InlineData(AudioSensitivityPreset.Low, 0.65d, 0.45d)]
    [InlineData(AudioSensitivityPreset.Normal, 0.55d, 0.35d)]
    [InlineData(AudioSensitivityPreset.High, 0.45d, 0.25d)]
    [InlineData(AudioSensitivityPreset.VeryHigh, 0.35d, 0.20d)]
    public void GetCryThresholds_даёт_пороги_плача_из_D14(AudioSensitivityPreset preset, double enter, double exit)
    {
        Assert.Equal((enter, exit), AudioSensitivityPresets.GetCryThresholds(preset));
    }

    [Fact]
    public void Неизвестный_пресет_для_порогов_плача_бросает_исключение()
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(
            () => AudioSensitivityPresets.GetCryThresholds((AudioSensitivityPreset)42));
        Assert.Equal("preset", exception.ParamName);
    }

    [Theory]
    [InlineData(AudioSensitivityPreset.VeryLow)]
    [InlineData(AudioSensitivityPreset.Low)]
    [InlineData(AudioSensitivityPreset.Normal)]
    [InlineData(AudioSensitivityPreset.High)]
    [InlineData(AudioSensitivityPreset.VeryHigh)]
    public void FromLoudThresholdDb_восстанавливает_пресет(AudioSensitivityPreset preset)
    {
        var threshold = AudioSensitivityPresets.GetLoudThresholdDb(preset);

        Assert.Equal(preset, AudioSensitivityPresets.FromLoudThresholdDb(threshold));
    }
}
