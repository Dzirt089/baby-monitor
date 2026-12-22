using BabyMonitor.Application.Media;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// Контракт снимка настроек доставки Parent → Child и сигнала состояния ИИ плача Child:
/// значение по умолчанию, валидация пресета через Enum.IsDefined, значимое сравнение записей
/// и сохранение флагов.
/// </summary>
public sealed class AudioDetectionSettingsSnapshotTests
{
    [Fact]
    public void Default_даёт_Normal_AutoCalibrate_true_CryAiEnabled_true()
    {
        var snapshot = AudioDetectionSettingsSnapshot.Default;

        Assert.Equal(AudioSensitivityPreset.Normal, snapshot.Sensitivity);
        Assert.True(snapshot.AutoCalibrate);
        Assert.True(snapshot.CryAiEnabled);
    }

    [Theory]
    [InlineData(AudioSensitivityPreset.VeryLow)]
    [InlineData(AudioSensitivityPreset.Low)]
    [InlineData(AudioSensitivityPreset.Normal)]
    [InlineData(AudioSensitivityPreset.High)]
    [InlineData(AudioSensitivityPreset.VeryHigh)]
    public void Конструктор_принимает_все_определённые_пресеты_и_сохраняет_поля(
        AudioSensitivityPreset preset)
    {
        var snapshot = new AudioDetectionSettingsSnapshot(preset, false, false);

        Assert.Equal(preset, snapshot.Sensitivity);
        Assert.False(snapshot.AutoCalibrate);
        Assert.False(snapshot.CryAiEnabled);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(5)]
    [InlineData(42)]
    public void Неизвестный_пресет_отклоняется_валидацией_Enum_IsDefined(int rawPreset)
    {
        Assert.ThrowsAny<ArgumentException>(
            () => new AudioDetectionSettingsSnapshot((AudioSensitivityPreset)rawPreset, true, true));
    }

    [Fact]
    public void Снимок_сравнивается_по_значениям_всех_трёх_полей()
    {
        var first = new AudioDetectionSettingsSnapshot(AudioSensitivityPreset.High, true, false);

        Assert.Equal(first, new AudioDetectionSettingsSnapshot(AudioSensitivityPreset.High, true, false));
        Assert.NotEqual(first, new AudioDetectionSettingsSnapshot(AudioSensitivityPreset.Low, true, false));
        Assert.NotEqual(first, new AudioDetectionSettingsSnapshot(AudioSensitivityPreset.High, false, false));
        Assert.NotEqual(first, new AudioDetectionSettingsSnapshot(AudioSensitivityPreset.High, true, true));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void CrySignal_хранит_состояние_Active_и_Confirmed(bool active, bool confirmed)
    {
        var signal = new CrySignal(active, confirmed);

        Assert.Equal(active, signal.Active);
        Assert.Equal(confirmed, signal.Confirmed);
    }

    [Fact]
    public void CrySignal_сравнивается_по_значениям()
    {
        Assert.Equal(new CrySignal(true, false), new CrySignal(true, false));
        Assert.NotEqual(new CrySignal(true, false), new CrySignal(true, true));
        Assert.NotEqual(new CrySignal(true, false), new CrySignal(false, false));
    }
}
