using System.Security.Cryptography;
using BabyMonitor.Application.Pairing;

namespace BabyMonitor.Application.Tests.Pairing;

/// <summary>
/// P15: ошибка несовместимой версии протокола подсказывает пользователю обновить приложение
/// на обоих устройствах, не меняя стабильный код ошибки.
/// </summary>
public sealed class PairingVersionErrorMessageTests
{
    [Fact]
    public async Task Parent_неподдерживаемая_версия_советует_обновить_приложение_на_обоих_устройствах()
    {
        var time = new MutableTimeProvider();
        using var childKeys = new FakePairingKeyStore();
        using var parentKeys = new FakePairingKeyStore();
        using var ephemeral = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var invitation = new PairingInvitation(
            PairingConstants.ProtocolVersion + 1,
            "token",
            time.GetUtcNow() + PairingConstants.InvitationLifetime,
            childKeys.Identity,
            ephemeral.ExportSubjectPublicKeyInfo(),
            [1, 2, 3]);

        var result = await ParentPairingSession.AcceptAsync(
            PairingQrCodec.Encode(invitation),
            parentKeys,
            time,
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(PairingErrorCodes.UnsupportedVersion, result.Error!.Code);
        Assert.Contains("обновите приложение", result.Error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("обоих устройствах", result.Error.Message, StringComparison.OrdinalIgnoreCase);
    }
}
