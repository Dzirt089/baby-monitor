using BabyMonitor.Application.Updates;

namespace BabyMonitor.Application.Tests.Updates;

/// <summary>
/// Characterisation-границы AppUpdateManifestValidator: допустимые versionCode, точные лимиты строк,
/// максимальный размер APK и SHA-256 в верхнем регистре.
/// </summary>
public sealed class AppUpdateManifestValidatorTests
{
    private const string PackageId = "io.github.dzirt089.babymonitor";

    [Fact]
    public void Допустимые_границы_versionCode_1_и_2_100_000_000_проходят()
    {
        Assert.True(AppUpdateManifestValidator.IsValidVersionCode(1));
        Assert.True(AppUpdateManifestValidator.IsValidVersionCode(2_100_000_000));
        Assert.Null(AppUpdateManifestValidator.Validate(CreateManifest(versionCode: 1)));
        Assert.Null(AppUpdateManifestValidator.Validate(CreateManifest(versionCode: 2_100_000_000)));
    }

    [Fact]
    public void versionCode_вне_диапазона_отклоняется()
    {
        Assert.False(AppUpdateManifestValidator.IsValidVersionCode(0));
        Assert.False(AppUpdateManifestValidator.IsValidVersionCode(2_100_000_001));
        Assert.NotNull(AppUpdateManifestValidator.Validate(CreateManifest(versionCode: 0)));
        Assert.NotNull(AppUpdateManifestValidator.Validate(CreateManifest(versionCode: 2_100_000_001)));
    }

    [Fact]
    public void Точные_длины_versionName_packageId_notes_принимаются()
    {
        var manifest = CreateManifest(
            versionName: new string('v', AppUpdateManifestValidator.MaxVersionNameLength),
            packageId: new string('p', AppUpdateManifestValidator.MaxPackageIdLength),
            notes: new string('n', AppUpdateManifestValidator.MaxNotesLength));

        Assert.Null(AppUpdateManifestValidator.Validate(manifest));
    }

    [Fact]
    public void Длины_больше_лимита_отклоняются()
    {
        Assert.NotNull(AppUpdateManifestValidator.Validate(
            CreateManifest(versionName: new string('v', AppUpdateManifestValidator.MaxVersionNameLength + 1))));
        Assert.NotNull(AppUpdateManifestValidator.Validate(
            CreateManifest(packageId: new string('p', AppUpdateManifestValidator.MaxPackageIdLength + 1))));
        Assert.NotNull(AppUpdateManifestValidator.Validate(
            CreateManifest(notes: new string('n', AppUpdateManifestValidator.MaxNotesLength + 1))));
    }

    [Fact]
    public void sizeBytes_равный_максимуму_принимается_а_больше_отклоняется()
    {
        Assert.Null(AppUpdateManifestValidator.Validate(
            CreateManifest(sizeBytes: AppUpdateManifestValidator.MaxApkSizeBytes)));
        Assert.NotNull(AppUpdateManifestValidator.Validate(
            CreateManifest(sizeBytes: AppUpdateManifestValidator.MaxApkSizeBytes + 1)));
    }

    [Fact]
    public void SHA256_в_верхнем_регистре_принимается()
    {
        var upperCaseSha256 = new string('A', AppUpdateManifestValidator.Sha256HexLength);

        Assert.True(AppUpdateManifestValidator.IsValidSha256(upperCaseSha256));
        Assert.Null(AppUpdateManifestValidator.Validate(CreateManifest(sha256: upperCaseSha256)));
    }

    private static AppUpdateManifest CreateManifest(
        int versionCode = 501,
        string versionName = "0.5.1",
        string packageId = PackageId,
        string? notes = "test notes",
        string? sha256 = null,
        long sizeBytes = 1024) =>
        new(
            AppUpdateManifestValidator.SupportedSchemaVersion,
            packageId,
            versionName,
            versionCode,
            "BabyMonitor-0.5.1.apk",
            sha256 ?? new string('a', AppUpdateManifestValidator.Sha256HexLength),
            sizeBytes,
            notes,
            null);
}
