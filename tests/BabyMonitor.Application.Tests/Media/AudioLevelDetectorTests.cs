using System.Buffers.Binary;
using BabyMonitor.Application.Abstractions.Audio;
using BabyMonitor.Application.Media;

namespace BabyMonitor.Application.Tests.Media;

public sealed class AudioLevelDetectorTests
{
    private static readonly int FrameBytes = AudioFormat.Default.Frame20MsBytes;

    [Fact]
    public void Тишина_не_включает_attention()
    {
        var detector = new AudioLevelDetector();

        for (var index = 0; index < 50; index++)
        {
            Assert.False(detector.Process(CreatePcm(0)));
        }

        Assert.False(detector.IsAttentionActive);
    }

    [Fact]
    public void Тихий_шум_ниже_порога_не_включает_attention()
    {
        var detector = new AudioLevelDetector();

        for (var index = 0; index < 50; index++)
        {
            Assert.False(detector.Process(CreatePcm(200)));
        }

        Assert.False(detector.IsAttentionActive);
    }

    [Fact]
    public void DefaultAttackFrames_громких_кадров_подряд_включают_attention()
    {
        // D4: атака 10 кадров = 200 мс (было 3 кадра = 60 мс).
        var detector = new AudioLevelDetector();

        for (var index = 0; index < AudioLevelOptions.DefaultAttackFrames - 1; index++)
        {
            Assert.False(detector.Process(CreatePcm(2000)), $"Кадр {index} до заполнения окна не должен включать attention.");
        }

        Assert.True(detector.Process(CreatePcm(2000)));
        Assert.True(detector.IsAttentionActive);
    }

    [Fact]
    public void Одиночный_громкий_щелчок_не_включает_attention()
    {
        var detector = new AudioLevelDetector();

        Assert.False(detector.Process(CreatePcm(2000)));
        for (var index = 0; index < 50; index++)
        {
            Assert.False(detector.Process(CreatePcm(0)));
        }

        Assert.False(detector.IsAttentionActive);
    }

    [Fact]
    public void После_громкого_звука_attention_держится_hold_и_снимается()
    {
        var options = new AudioLevelOptions(holdFrames: 10);
        var detector = new AudioLevelDetector(options);

        for (var index = 0; index < AudioLevelOptions.DefaultAttackFrames; index++)
        {
            detector.Process(CreatePcm(2000));
        }

        Assert.True(detector.IsAttentionActive);

        for (var index = 0; index < options.HoldFrames - 1; index++)
        {
            Assert.True(detector.Process(CreatePcm(0)));
        }

        Assert.False(detector.Process(CreatePcm(0)));
        Assert.False(detector.IsAttentionActive);
    }

    [Fact]
    public void Промежуточный_уровень_не_включает_attention_и_не_продлевает_hold()
    {
        var options = new AudioLevelOptions(holdFrames: 5);
        var detector = new AudioLevelDetector(options);

        Assert.False(detector.Process(CreatePcm(700)));
        for (var index = 0; index < 20; index++)
        {
            Assert.False(detector.Process(CreatePcm(700)));
        }

        Assert.False(detector.IsAttentionActive);
    }

    [Fact]
    public void RMS_окно_не_включает_attention_от_одиночных_пиков_в_разных_кадрах()
    {
        // D4/F07: один громкий сэмпл на кадр (пик 15000 ≈ −6.8 dBFS — старый peak-детектор
        // сработал бы за 3 кадра), но RMS окна 200 мс ≈ −36.6 dBFS ниже порога входа −30 dBFS,
        // поэтому attention не включается.
        var detector = new AudioLevelDetector();
        var spikeFrame = CreatePcmWithSingleSpike(15000);

        for (var index = 0; index < AudioLevelOptions.DefaultAttackFrames; index++)
        {
            Assert.False(detector.Process(spikeFrame), $"Одиночный пик в кадре {index} не должен включать attention.");
        }

        Assert.False(detector.IsAttentionActive);
    }

    [Fact]
    public void Короткий_стук_100мс_не_включает_attention()
    {
        // D4: 5 громких кадров = 100 мс меньше атаки 200 мс. Кадр 1400/32768 ≈ −27.4 dBFS выше
        // порога входа (старый peak-детектор сработал бы за 3 кадра), но среднее по окну 200 мс
        // при 5 громких и 5 тихих кадрах ≈ −30.4 dBFS ниже −30 dBFS — attention не включается.
        var detector = new AudioLevelDetector();

        for (var index = 0; index < 5; index++)
        {
            Assert.False(detector.Process(CreatePcm(1400)));
        }

        for (var index = 0; index < 30; index++)
        {
            Assert.False(detector.Process(CreatePcm(0)));
        }

        Assert.False(detector.IsAttentionActive);
    }

    [Fact]
    public void Плач_200мс_включает_attention()
    {
        var detector = new AudioLevelDetector();

        for (var index = 0; index < AudioLevelOptions.DefaultAttackFrames; index++)
        {
            Assert.Equal(index == AudioLevelOptions.DefaultAttackFrames - 1, detector.Process(CreatePcm(2000)));
        }

        Assert.True(detector.IsAttentionActive);
    }

    [Fact]
    public void Промежуточный_уровень_сбрасывает_счётчик_выхода()
    {
        // D4/F08: промежуточный кадр (между Quiet и Loud) сбрасывает счётчик тихих кадров;
        // выход наступает только после HoldFrames тихих кадров подряд.
        var options = new AudioLevelOptions(holdFrames: 5);
        var detector = new AudioLevelDetector(options);

        for (var index = 0; index < AudioLevelOptions.DefaultAttackFrames; index++)
        {
            detector.Process(CreatePcm(2000));
        }

        Assert.True(detector.IsAttentionActive);

        for (var index = 0; index < 4; index++)
        {
            Assert.True(detector.Process(CreatePcm(0)), $"Тихий кадр {index} не должен снимать attention.");
        }

        // 700/32768 ≈ −33.4 dBFS: ниже порога входа −30, но выше порога выхода −38.
        Assert.True(detector.Process(CreatePcm(700)));

        for (var index = 0; index < 4; index++)
        {
            Assert.True(detector.Process(CreatePcm(0)), $"Тихий кадр {index} после сброса не должен снимать attention.");
        }

        Assert.False(detector.Process(CreatePcm(0)));
        Assert.False(detector.IsAttentionActive);
    }

    [Fact]
    public void Авто_калибровка_поднимает_порог_при_шумном_фоне()
    {
        // D13: фон 330/32768 ≈ −39.9 dBFS → фоновая оценка ≈ −39.9, эффективный порог ≈ −27.9 dBFS
        // (max(−30, фон + 12)).
        var options = AudioLevelOptionsForAutoCalibration();
        var detector = new AudioLevelDetector(options);

        for (var index = 0; index < 150; index++)
        {
            Assert.False(detector.Process(CreatePcm(330)), $"Фоновый кадр {index} не должен включать attention.");
        }

        Assert.NotNull(detector.NoiseFloorDb);
        Assert.InRange(detector.NoiseFloorDb!.Value, -40.5d, -39.5d);
        var effectiveThresholdDb = detector.NoiseFloorDb!.Value + options.NoiseFloorMarginDb;
        Assert.InRange(effectiveThresholdDb, -29d, -27.5d);

        // Звук −29 dBFS (амплитуда 1163) выше базового −30, но ниже поднятого порога: attention не включается.
        for (var index = 0; index < AudioLevelOptions.DefaultAttackFrames; index++)
        {
            Assert.False(detector.Process(CreatePcm(1163)), "Звук −29 dBFS ниже поднятого порога не должен включать attention.");
        }

        // Звук −18 dBFS (амплитуда 4125) выше поднятого порога: attention включается.
        for (var index = 0; index < AudioLevelOptions.DefaultAttackFrames; index++)
        {
            detector.Process(CreatePcm(4125));
        }

        Assert.True(detector.IsAttentionActive);
    }

    [Fact]
    public void Фон_не_обучается_во_время_attention()
    {
        var options = new AudioLevelOptions(autoCalibrate: true);
        var detector = new AudioLevelDetector(options);

        // Фон 300/32768 ≈ −40.8 dBFS: оценка фона обучается вне attention.
        for (var index = 0; index < AudioLevelOptions.DefaultAttackFrames; index++)
        {
            detector.Process(CreatePcm(300));
        }

        while (!detector.IsAttentionActive)
        {
            detector.Process(CreatePcm(2000));
        }

        Assert.NotNull(detector.NoiseFloorDb);
        var floorDuringAttention = detector.NoiseFloorDb!.Value;

        // Во время attention окно заполняется промежуточным уровнем 700 (−33.4 dBFS): ниже порога
        // входа −30, но выше порога выхода −38 — attention удерживается, а фон не должен обучаться.
        for (var index = 0; index < 30; index++)
        {
            Assert.True(detector.Process(CreatePcm(700)), $"Промежуточный кадр {index} не должен снимать attention.");
        }

        Assert.Equal(floorDuringAttention, detector.NoiseFloorDb!.Value, 6);
    }

    [Fact]
    public void UpdateOptions_меняет_чувствительность_на_лету()
    {
        var detector = new AudioLevelDetector(
            AudioSensitivityPresets.CreateOptions(AudioSensitivityPreset.Normal, autoCalibrate: false));

        // −32.6 dBFS (амплитуда 771) при «Средней» (−30) attention не включает.
        for (var index = 0; index < AudioLevelOptions.DefaultAttackFrames; index++)
        {
            Assert.False(detector.Process(CreatePcm(771)));
        }

        detector.UpdateOptions(AudioSensitivityPresets.CreateOptions(AudioSensitivityPreset.VeryHigh, autoCalibrate: false));

        // После переключения на «Очень высокую» (−36) тот же звук включает attention без пересоздания.
        for (var index = 0; index < AudioLevelOptions.DefaultAttackFrames; index++)
        {
            detector.Process(CreatePcm(771));
        }

        Assert.True(detector.IsAttentionActive);

        for (var index = 0; index < AudioLevelOptions.DefaultHoldFrames; index++)
        {
            detector.Process(CreatePcm(0));
        }

        Assert.False(detector.IsAttentionActive);

        // «Очень низкая» (−24): звук −27 dBFS (амплитуда 1460) больше не включает attention.
        detector.UpdateOptions(AudioSensitivityPresets.CreateOptions(AudioSensitivityPreset.VeryLow, autoCalibrate: false));
        for (var index = 0; index < AudioLevelOptions.DefaultAttackFrames; index++)
        {
            Assert.False(detector.Process(CreatePcm(1460)), $"Звук −27 dBFS не должен включать attention при пресете VeryLow (кадр {index}).");
        }

        Assert.False(detector.IsAttentionActive);

        // Более громкий звук −20.8 dBFS (амплитуда 3000) при «Очень низкой» включает attention.
        for (var index = 0; index < AudioLevelOptions.DefaultAttackFrames; index++)
        {
            detector.Process(CreatePcm(3000));
        }

        Assert.True(detector.IsAttentionActive);
    }

    [Fact]
    public void UpdateOptions_не_сбрасывает_текущее_состояние_attention()
    {
        var detector = new AudioLevelDetector(new AudioLevelOptions(holdFrames: 10));

        for (var index = 0; index < AudioLevelOptions.DefaultAttackFrames; index++)
        {
            detector.Process(CreatePcm(2000));
        }

        Assert.True(detector.IsAttentionActive);

        detector.UpdateOptions(AudioSensitivityPresets.CreateOptions(AudioSensitivityPreset.Low, autoCalibrate: false));

        Assert.True(detector.IsAttentionActive);
        Assert.True(detector.Process(CreatePcm(700)));
    }

    [Fact]
    public void UpdateOptions_null_бросает_ArgumentNullException()
    {
        var detector = new AudioLevelDetector();

        Assert.Throws<ArgumentNullException>(() => detector.UpdateOptions(null!));
    }

    [Fact]
    public void Промежуточный_уровень_между_порогами_удерживает_attention_по_гистерезису()
    {
        var options = new AudioLevelOptions(holdFrames: 5);
        var detector = new AudioLevelDetector(options);

        for (var index = 0; index < AudioLevelOptions.DefaultAttackFrames; index++)
        {
            detector.Process(CreatePcm(2000));
        }

        Assert.True(detector.IsAttentionActive);

        // 700/32768 ≈ −33.4 dBFS: ниже порога входа −30, но выше порога выхода −38.
        for (var index = 0; index < 20; index++)
        {
            Assert.True(
                detector.Process(CreatePcm(700)),
                $"Промежуточный кадр {index} не должен снимать attention.");
        }

        for (var index = 0; index < options.HoldFrames - 1; index++)
        {
            Assert.True(detector.Process(CreatePcm(0)));
        }

        Assert.False(detector.Process(CreatePcm(0)));
        Assert.False(detector.IsAttentionActive);
    }

    [Fact]
    public void Промежуточный_уровень_после_тишины_не_включает_attention()
    {
        var options = new AudioLevelOptions(holdFrames: 5);
        var detector = new AudioLevelDetector(options);

        for (var index = 0; index < 20; index++)
        {
            Assert.False(detector.Process(CreatePcm(700)));
        }

        Assert.False(detector.IsAttentionActive);
    }

    [Fact]
    public void Громкий_звук_после_тишины_снова_включает_attention()
    {
        var options = new AudioLevelOptions(holdFrames: 5);
        var detector = new AudioLevelDetector(options);

        for (var index = 0; index < AudioLevelOptions.DefaultAttackFrames; index++)
        {
            detector.Process(CreatePcm(2000));
        }

        Assert.True(detector.IsAttentionActive);

        for (var index = 0; index < 5; index++)
        {
            detector.Process(CreatePcm(0));
        }

        Assert.False(detector.IsAttentionActive);

        for (var index = 0; index < AudioLevelOptions.DefaultAttackFrames; index++)
        {
            detector.Process(CreatePcm(2000));
        }

        Assert.True(detector.IsAttentionActive);
    }

    [Fact]
    public void Тишина_с_нового_детектора_держит_LevelPercent_ноль_и_в_границах()
    {
        var detector = new AudioLevelDetector();

        Assert.Equal(0, detector.LevelPercent);

        for (var index = 0; index < 50; index++)
        {
            detector.Process(CreatePcm(0));
            Assert.Equal(0, detector.LevelPercent);
        }
    }

    [Fact]
    public void Громкий_звук_поднимает_LevelPercent_выше_тихого_и_растёт_с_амплитудой()
    {
        var fullScale = ProcessFrames(short.MaxValue, frames: 10);
        var loud = ProcessFrames(2000, frames: 10);
        var quiet = ProcessFrames(200, frames: 10);

        Assert.True(
            fullScale > loud && loud > quiet,
            $"Ожидалось fullScale(32767) > loud(2000) > quiet(200), факт: {fullScale}, {loud}, {quiet}.");
        Assert.True(loud > 40, $"Громкий звук (2000) должен давать заметно высокий уровень, факт: {loud}.");
        Assert.InRange(fullScale, 0, 100);
        Assert.InRange(loud, 0, 100);
        Assert.InRange(quiet, 0, 100);
    }

    [Fact]
    public void После_громкого_звука_один_тихий_кадр_снижает_но_не_обнуляет_LevelPercent_а_долгая_тишина_гасит()
    {
        var detector = new AudioLevelDetector();
        for (var index = 0; index < 10; index++)
        {
            detector.Process(CreatePcm(2000));
            Assert.InRange(detector.LevelPercent, 0, 100);
        }

        var loud = detector.LevelPercent;
        Assert.True(loud > 40, $"Перед спадом ожидался высокий уровень, факт: {loud}.");

        detector.Process(CreatePcm(0));
        var afterOneSilentFrame = detector.LevelPercent;
        Assert.True(
            afterOneSilentFrame < loud && afterOneSilentFrame > 0,
            $"Один тихий кадр должен снизить уровень, но не обнулить: было {loud}, стало {afterOneSilentFrame}.");

        for (var index = 0; index < 200; index++)
        {
            detector.Process(CreatePcm(0));
            Assert.InRange(detector.LevelPercent, 0, 100);
        }

        var afterSilence = detector.LevelPercent;
        Assert.True(
            afterSilence <= 1,
            $"После 200 кадров тишины уровень должен быть близок к нулю, факт: {afterSilence}.");
    }

    [Fact]
    public void Полномасштабный_отрицательный_пик_не_выводит_LevelPercent_за_100_и_даёт_высокий_уровень()
    {
        var detector = new AudioLevelDetector();

        for (var index = 0; index < 20; index++)
        {
            detector.Process(CreatePcm(short.MinValue));
            Assert.InRange(detector.LevelPercent, 0, 100);
        }

        var level = detector.LevelPercent;
        Assert.InRange(level, 0, 100);
        Assert.True(level > 80, $"Полномасштабный пик должен давать высокий уровень, факт: {level}.");
    }

    [Fact]
    public void Промежуточный_уровень_700_даёт_LevelPercent_больше_нуля_без_attention()
    {
        var detector = new AudioLevelDetector();

        for (var index = 0; index < 10; index++)
        {
            Assert.False(detector.Process(CreatePcm(700)));
            Assert.InRange(detector.LevelPercent, 0, 100);
        }

        Assert.False(detector.IsAttentionActive);
        Assert.True(detector.LevelPercent > 0, "Промежуточный уровень 700 должен давать LevelPercent > 0.");
    }

    [Theory]
    [InlineData(AudioSensitivityPreset.VeryLow, -17d)]
    [InlineData(AudioSensitivityPreset.Low, -20d)]
    [InlineData(AudioSensitivityPreset.Normal, -23d)]
    [InlineData(AudioSensitivityPreset.High, -26d)]
    [InlineData(AudioSensitivityPreset.VeryHigh, -29d)]
    public void Авто_калибровка_при_фоне_минус_35_dBFS_даёт_разные_эффективные_пороги_пресетов(
        AudioSensitivityPreset preset,
        double expectedEffectiveThresholdDb)
    {
        // effectiveLoud = max(LoudThresholdDb, noiseFloor + 12 + (LoudThresholdDb − (−30))).
        // attackFrames=1 изолирует порог от сглаживания окна: обучение фона на кадре не успевает
        // подтянуть порог к пробному тону во время заполнения 10-кадрового окна.
        var options = CreatePresetOptionsForFormula(preset, attackFrames: 1);
        var detector = new AudioLevelDetector(options);
        CalibrateNoiseFloor(detector, backgroundDb: -35d, frames: 200);

        Assert.NotNull(detector.NoiseFloorDb);
        Assert.InRange(detector.NoiseFloorDb!.Value, -35.5d, -34.5d);
        var expectedFromActualFloor = Math.Max(
            options.LoudThresholdDb,
            detector.NoiseFloorDb.Value
                + options.NoiseFloorMarginDb
                + (options.LoudThresholdDb - AudioLevelOptions.DefaultLoudThresholdDb));
        Assert.InRange(
            expectedFromActualFloor,
            expectedEffectiveThresholdDb - 0.5d,
            expectedEffectiveThresholdDb + 0.5d);

        // На 1 дБ выше эффективного порога attention включается.
        var above = CreatePcm(AmplitudeForDb(expectedFromActualFloor + 1d));
        Assert.True(
            detector.Process(above),
            $"Звук на 1 дБ выше эффективного порога {expectedEffectiveThresholdDb} dBFS должен включать attention.");

        // На 1 дБ ниже — не включается (свежий детектор, чтобы обучение фона не сдвигало порог).
        var belowDetector = new AudioLevelDetector(options);
        CalibrateNoiseFloor(belowDetector, backgroundDb: -35d, frames: 200);

        var below = CreatePcm(AmplitudeForDb(expectedFromActualFloor - 1d));
        Assert.False(
            belowDetector.Process(below),
            $"Звук на 1 дБ ниже эффективного порога {expectedEffectiveThresholdDb} dBFS не должен включать attention.");
    }

    [Fact]
    public void При_фоне_минус_35_dBFS_VeryHigh_срабатывает_на_более_тихий_звук_чем_VeryLow()
    {
        var veryHighDetector = new AudioLevelDetector(
            AudioSensitivityPresets.CreateOptions(AudioSensitivityPreset.VeryHigh, autoCalibrate: true));
        var veryLowDetector = new AudioLevelDetector(
            AudioSensitivityPresets.CreateOptions(AudioSensitivityPreset.VeryLow, autoCalibrate: true));
        CalibrateNoiseFloor(veryHighDetector, backgroundDb: -35d, frames: 200);
        CalibrateNoiseFloor(veryLowDetector, backgroundDb: -35d, frames: 200);
        // −24 dBFS выше порога VeryHigh (−29), но ниже VeryLow (−17).
        var tone = CreatePcm(AmplitudeForDb(-24d));

        for (var index = 0; index < 20; index++)
        {
            veryHighDetector.Process(tone);
            veryLowDetector.Process(tone);
        }

        Assert.True(veryHighDetector.IsAttentionActive, "VeryHigh при фоне −35 dBFS должен срабатывать на звук −24 dBFS.");
        Assert.False(veryLowDetector.IsAttentionActive, "VeryLow при фоне −35 dBFS не должен срабатывать на звук −24 dBFS.");
    }

    [Fact]
    public void Авто_калибровка_обучает_фон_когда_windowRms_выше_порога_пресета_но_ниже_эффективного()
    {
        var options = AudioSensitivityPresets.CreateOptions(AudioSensitivityPreset.Normal, autoCalibrate: true);
        var detector = new AudioLevelDetector(options);
        var quietFloor = CreatePcm(AmplitudeForDb(-35d));
        for (var index = 0; index < 30; index++)
        {
            Assert.False(detector.Process(quietFloor));
        }

        Assert.NotNull(detector.NoiseFloorDb);
        var initialFloor = detector.NoiseFloorDb!.Value;

        // «Громкий фон» −26 dBFS: выше порога пресета −30, но ниже эффективного порога
        // max(−30, фон + 12) ≈ −23 после первичной оценки фона.
        var loudBackground = CreatePcm(AmplitudeForDb(-26d));
        for (var index = 0; index < 150; index++)
        {
            Assert.False(
                detector.Process(loudBackground),
                $"Кадр громкого фона {index} не должен включать attention.");
        }

        Assert.NotNull(detector.NoiseFloorDb);
        Assert.True(
            detector.NoiseFloorDb.Value > -29d,
            $"Фон должен обучаться выше порога пресета: было {initialFloor:F2}, стало {detector.NoiseFloorDb.Value:F2} dBFS.");
        Assert.False(detector.IsAttentionActive);

        // Поднятый эффективный порог (≈ фон + 12) пропускает громкий звук −10 dBFS.
        var loud = CreatePcm(AmplitudeForDb(-10d));
        for (var index = 0; index < 20; index++)
        {
            detector.Process(loud);
        }

        Assert.True(detector.IsAttentionActive);
    }

    [Fact]
    public void При_выключенном_AutoCalibrate_порог_равен_пресету_и_фон_не_обучается()
    {
        var options = AudioSensitivityPresets.CreateOptions(AudioSensitivityPreset.Normal, autoCalibrate: false);
        var detector = new AudioLevelDetector(options);
        var quiet = CreatePcm(AmplitudeForDb(-40d));
        for (var index = 0; index < 30; index++)
        {
            Assert.False(detector.Process(quiet));
        }

        Assert.Null(detector.NoiseFloorDb);

        var below = CreatePcm(AmplitudeForDb(-32d));
        for (var index = 0; index < AudioLevelOptions.DefaultAttackFrames; index++)
        {
            Assert.False(detector.Process(below));
        }

        Assert.Null(detector.NoiseFloorDb);

        var above = CreatePcm(AmplitudeForDb(-28d));
        for (var index = 0; index < AudioLevelOptions.DefaultAttackFrames; index++)
        {
            detector.Process(above);
        }

        Assert.True(detector.IsAttentionActive);
        Assert.Null(detector.NoiseFloorDb);
    }

    [Fact]
    public void Переключение_AutoCalibrate_false_на_лету_возвращает_порог_пресета()
    {
        var detector = new AudioLevelDetector(
            AudioSensitivityPresets.CreateOptions(AudioSensitivityPreset.Normal, autoCalibrate: true));
        var background = CreatePcm(AmplitudeForDb(-35d));
        for (var index = 0; index < 30; index++)
        {
            Assert.False(detector.Process(background));
        }

        Assert.NotNull(detector.NoiseFloorDb);
        // При автокалибровке эффективный порог ≈ −23 dBFS (фон −35 + 12): звук −26 не громкий.
        var tone = CreatePcm(AmplitudeForDb(-26d));
        for (var index = 0; index < AudioLevelOptions.DefaultAttackFrames; index++)
        {
            Assert.False(detector.Process(tone));
        }

        detector.UpdateOptions(AudioSensitivityPresets.CreateOptions(AudioSensitivityPreset.Normal, autoCalibrate: false));

        Assert.True(
            detector.Process(tone),
            "После выключения автокалибровки порог должен стать −30 dBFS, и звук −26 dBFS громкий.");
    }

    private static AudioLevelOptions CreatePresetOptionsForFormula(AudioSensitivityPreset preset, int attackFrames)
    {
        var presetOptions = AudioSensitivityPresets.CreateOptions(preset, autoCalibrate: true);
        return new AudioLevelOptions(
            loudThresholdDb: presetOptions.LoudThresholdDb,
            quietThresholdDb: presetOptions.QuietThresholdDb,
            attackFrames: attackFrames,
            holdFrames: presetOptions.HoldFrames,
            autoCalibrate: true,
            noiseFloorMarginDb: presetOptions.NoiseFloorMarginDb);
    }

    /// <summary>
    /// Обучает оценку фона до <paramref name="backgroundDb"/>: сначала более тихий фон ниже самого
    /// низкого порога пресета (−36 dBFS), иначе для VeryHigh фон −35 dBFS выше стартового порога
    /// и attention включается до обучения фона.
    /// </summary>
    private static void CalibrateNoiseFloor(
        AudioLevelDetector detector,
        double backgroundDb,
        int frames)
    {
        var quiet = CreatePcm(AmplitudeForDb(-40d));
        for (var index = 0; index < 15; index++)
        {
            Assert.False(detector.Process(quiet), $"Тихий фон кадр {index} не должен включать attention.");
        }

        var background = CreatePcm(AmplitudeForDb(backgroundDb));
        for (var index = 0; index < frames; index++)
        {
            Assert.False(detector.Process(background), $"Фоновый кадр {index} не должен включать attention.");
        }
    }

    private static short AmplitudeForDb(double decibels)
    {
        var amplitude = 32768d * Math.Pow(10d, decibels / 20d);
        return (short)Math.Clamp(Math.Round(amplitude, MidpointRounding.AwayFromZero), short.MinValue, short.MaxValue);
    }

    private static int ProcessFrames(short amplitude, int frames)
    {
        var detector = new AudioLevelDetector();
        var level = 0;
        for (var index = 0; index < frames; index++)
        {
            detector.Process(CreatePcm(amplitude));
            level = detector.LevelPercent;
            Assert.InRange(level, 0, 100);
        }

        return level;
    }

    private static AudioLevelOptions AudioLevelOptionsForAutoCalibration() =>
        new(autoCalibrate: true);

    private static byte[] CreatePcm(short amplitude)
    {
        var frame = new byte[FrameBytes];
        for (var offset = 0; offset < frame.Length; offset += sizeof(short))
        {
            BinaryPrimitives.WriteInt16LittleEndian(frame.AsSpan(offset, sizeof(short)), amplitude);
        }

        return frame;
    }

    private static byte[] CreatePcmWithSingleSpike(short amplitude)
    {
        var frame = new byte[FrameBytes];
        BinaryPrimitives.WriteInt16LittleEndian(frame.AsSpan(0, sizeof(short)), amplitude);
        return frame;
    }
}
