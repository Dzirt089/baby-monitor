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
    public void Три_громких_кадра_подряд_включают_attention()
    {
        var detector = new AudioLevelDetector();

        Assert.False(detector.Process(CreatePcm(2000)));
        Assert.False(detector.Process(CreatePcm(2000)));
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

        Assert.False(detector.Process(CreatePcm(2000)));
        Assert.False(detector.Process(CreatePcm(2000)));
        Assert.True(detector.Process(CreatePcm(2000)));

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

        for (var index = 0; index < 3; index++)
        {
            detector.Process(CreatePcm(2000));
        }

        Assert.True(detector.IsAttentionActive);

        for (var index = 0; index < 5; index++)
        {
            detector.Process(CreatePcm(0));
        }

        Assert.False(detector.IsAttentionActive);

        for (var index = 0; index < 3; index++)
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

    private static byte[] CreatePcm(short amplitude)
    {
        var frame = new byte[FrameBytes];
        for (var offset = 0; offset < frame.Length; offset += sizeof(short))
        {
            BinaryPrimitives.WriteInt16LittleEndian(frame.AsSpan(offset, sizeof(short)), amplitude);
        }

        return frame;
    }
}
