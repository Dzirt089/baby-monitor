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
