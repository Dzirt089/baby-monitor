using System.Buffers.Binary;
using BabyMonitor.Infrastructure.Signaling;

namespace BabyMonitor.Infrastructure.Tests.Signaling;

/// <summary>
/// Contract-тесты протокола signaling v2: номер версии, зафиксированные значения новых типов
/// кадров/сообщений (Settings/SettingsAck/CryState/CryStateAck) и лимит payload новых
/// control-кадров (MaxControlBytes).
/// </summary>
public sealed class SignalingProtocolV2Tests
{
    [Fact]
    public void CurrentVersion_равен_2()
    {
        Assert.Equal((ushort)2, SignalingProtocol.CurrentVersion);
    }

    [Fact]
    public void Новые_типы_кадров_имеют_зафиксированные_значения()
    {
        Assert.Equal((byte)9, (byte)SignalingFrameType.Settings);
        Assert.Equal((byte)10, (byte)SignalingFrameType.SettingsAck);
        Assert.Equal((byte)11, (byte)SignalingFrameType.CryState);
        Assert.Equal((byte)12, (byte)SignalingFrameType.CryStateAck);
    }

    [Fact]
    public void Новые_типы_сообщений_имеют_зафиксированные_значения()
    {
        Assert.Equal(7, (int)SignalingMessageKind.Settings);
        Assert.Equal(8, (int)SignalingMessageKind.SettingsAck);
        Assert.Equal(9, (int)SignalingMessageKind.CryState);
        Assert.Equal(10, (int)SignalingMessageKind.CryStateAck);
    }

    [Theory]
    [InlineData((byte)9)]
    [InlineData((byte)10)]
    [InlineData((byte)11)]
    [InlineData((byte)12)]
    public void Лимит_payload_новых_типов_кадров_равен_MaxControlBytes(byte frameType)
    {
        Assert.Equal(
            SignalingProtocol.MaxControlBytes,
            SignalingProtocol.GetMaxPayloadBytes((SignalingFrameType)frameType));
    }

    [Fact]
    public async Task FrameCodec_отклоняет_settings_больше_MaxControlBytes_без_чтения_payload()
    {
        var header = new byte[SignalingProtocol.FrameHeaderBytes];
        header[0] = (byte)SignalingFrameType.Settings;
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(1), SignalingProtocol.MaxControlBytes + 1);
        using var stream = new MemoryStream(header);

        await Assert.ThrowsAsync<SignalingProtocolException>(
            async () => await SignalingFrameCodec.ReadAsync(stream, CancellationToken.None));

        // Лимит проверен по заголовку до выделения/чтения payload.
        Assert.Equal(header.Length, stream.Position);
    }
}
