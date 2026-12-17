using System.Xml.Linq;

namespace BabyMonitor.Architecture.Tests;

/// <summary>
/// Гигиена AndroidManifest: минимальные разрешения для discovery (002), foreground monitoring (003)
/// pairing-камеры (006 phase 2) и автообновления (009: REQUEST_INSTALL_PACKAGES); отсутствие microphone permissions сверх явно необходимого
/// (Parent не должен получать RECORD_AUDIO «на всякий случай»).
/// </summary>
public sealed class AndroidManifestTests
{
    private static readonly XNamespace AndroidNamespace = "http://schemas.android.com/apk/res/android";

    private static readonly string[] ExpectedPermissions =
    [
        "android.permission.INTERNET",
        "android.permission.ACCESS_NETWORK_STATE",
        "android.permission.CHANGE_WIFI_MULTICAST_STATE",
        "android.permission.ACCESS_LOCAL_NETWORK",
        "android.permission.FOREGROUND_SERVICE",
        "android.permission.FOREGROUND_SERVICE_MICROPHONE",
        "android.permission.FOREGROUND_SERVICE_MEDIA_PLAYBACK",
        "android.permission.POST_NOTIFICATIONS",
        "android.permission.RECORD_AUDIO",
        "android.permission.CAMERA",
        "android.permission.REQUEST_INSTALL_PACKAGES",
        "android.permission.VIBRATE",
        "android.permission.ACCESS_NOTIFICATION_POLICY",
        "android.permission.USE_FULL_SCREEN_INTENT",
    ];

    private static readonly string[] ForbiddenPermissions =
    [
        "android.permission.CAPTURE_AUDIO_OUTPUT",
        "android.permission.MODIFY_AUDIO_SETTINGS",
    ];

    [Fact]
    public void Manifest_содержит_только_ожидаемые_permissions()
    {
        var manifest = LoadManifest();
        var permissions = ReadPermissions(manifest);

        var unexpected = permissions.Except(ExpectedPermissions, StringComparer.Ordinal).ToList();
        var missing = ExpectedPermissions.Except(permissions, StringComparer.Ordinal).ToList();

        Assert.True(
            unexpected.Count == 0 && missing.Count == 0,
            $"Ожидались permissions {ArchitectureTestSupport.FormatList(ExpectedPermissions)}; " +
            $"фактически {ArchitectureTestSupport.FormatList(permissions)}; " +
            $"лишние {ArchitectureTestSupport.FormatList(unexpected)}; отсутствуют {ArchitectureTestSupport.FormatList(missing)}.");
    }

    [Fact]
    public void Manifest_не_запрашивает_microphone_permissions()
    {
        var permissions = ReadPermissions(LoadManifest());

        var forbidden = permissions.Intersect(ForbiddenPermissions, StringComparer.Ordinal).ToList();

        Assert.True(
            forbidden.Count == 0,
            "Discovery не должен добавлять microphone/audio permissions: " + ArchitectureTestSupport.FormatList(forbidden));
    }


    [Fact]
    public void Merged_manifest_объявляет_foreground_service_с_типами_microphone_и_mediaPlayback()
    {
        var candidates = new[]
        {
            "src/BabyMonitor.App/obj/Debug/net10.0-android/AndroidManifest.xml",
            "src/BabyMonitor.App/obj/Release/net10.0-android/AndroidManifest.xml",
        }
        .Select(relative => ArchitectureTestSupport.GetPathFromRoot(relative))
        .Where(File.Exists)
        .ToArray();
        Assert.True(candidates.Length > 0, "Merged AndroidManifest.xml не найден: architecture test требует предварительного build.");

        XDocument? merged = null;
        foreach (var path in candidates)
        {
            var document = XDocument.Load(path);
            var hasService = document.Descendants()
                .Any(element => element.Name.LocalName == "service"
                    && ((string?)element.Attribute(AndroidNamespace + "name"))?.EndsWith("MonitoringForegroundService", StringComparison.Ordinal) == true);
            if (hasService)
            {
                merged = document;
                break;
            }
        }

        Assert.NotNull(merged);
        var service = merged!.Descendants()
            .Single(element => element.Name.LocalName == "service"
                && ((string?)element.Attribute(AndroidNamespace + "name"))!.EndsWith("MonitoringForegroundService", StringComparison.Ordinal));
        Assert.Equal("false", (string?)service.Attribute(AndroidNamespace + "exported"));
        var serviceType = (string?)service.Attribute(AndroidNamespace + "foregroundServiceType") ?? string.Empty;
        Assert.Contains("microphone", serviceType, StringComparison.Ordinal);
        Assert.Contains("mediaPlayback", serviceType, StringComparison.Ordinal);
    }

    [Fact]
    public void Android_audio_apis_используются_только_в_Platform_Android_Audio()
    {
        // 005 phase 2: AudioRecord/AudioTrack разрешены только в platform-адаптерах Audio;
        // Application/Domain/App их не видят (порты IAudioCapture/IAudioPlayback).
        var allowedDirectory = ArchitectureTestSupport.NormalizePath(
            ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.Platform.Android/Audio"));
        var violations = new List<string>();

        foreach (var filePath in ArchitectureTestSupport.FindCSharpFiles(ArchitectureTestSupport.GetPathFromRoot("src")))
        {
            var code = string.Join(
                '\n',
                File.ReadAllLines(filePath).Where(line =>
                {
                    var trimmed = line.TrimStart();
                    return !trimmed.StartsWith("//", StringComparison.Ordinal)
                        && !trimmed.StartsWith("*", StringComparison.Ordinal)
                        && !trimmed.StartsWith("/*", StringComparison.Ordinal);
                }));

            var containsAudioApi = code.Contains("AudioRecord", StringComparison.Ordinal)
                || code.Contains("AudioTrack", StringComparison.Ordinal);
            if (!containsAudioApi)
            {
                continue;
            }

            if (!filePath.StartsWith(allowedDirectory, StringComparison.OrdinalIgnoreCase))
            {
                violations.Add(Path.GetRelativePath(ArchitectureTestSupport.FindRepositoryRoot(), filePath));
            }
        }

        Assert.True(
            violations.Count == 0,
            "AudioRecord/AudioTrack допускаются только в Platform.Android/Audio (порты IAudioCapture/IAudioPlayback): " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void Manifest_объявляет_камеру_необязательной_для_pairing_UI()
    {
        var manifest = LoadManifest();

        var cameraFeature = manifest.Descendants()
            .Where(element => element.Name.LocalName == "uses-feature")
            .SingleOrDefault(element =>
                string.Equals(
                    (string?)element.Attribute(AndroidNamespace + "name"),
                    "android.hardware.camera.any",
                    StringComparison.Ordinal));

        Assert.NotNull(cameraFeature);
        Assert.Equal("false", (string?)cameraFeature!.Attribute(AndroidNamespace + "required"));

        // CAMERA — единственное camera-related разрешение: никакие audio/capture permissions не нужны.
        var permissions = ReadPermissions(manifest);
        Assert.Contains("android.permission.CAMERA", permissions, StringComparer.Ordinal);
    }

    [Fact]
    public void Manifest_объявляет_icon_и_roundIcon()
    {
        var manifest = LoadManifest();
        var application = manifest.Root?.Elements().SingleOrDefault(element => element.Name.LocalName == "application");
        Assert.NotNull(application);
        Assert.Equal("@mipmap/appicon", (string?)application!.Attribute(AndroidNamespace + "icon"));
        Assert.Equal("@mipmap/appicon", (string?)application.Attribute(AndroidNamespace + "roundIcon"));
    }

    [Fact]
    public void Manifest_запрещает_backup_пользовательских_данных()
    {
        var manifest = LoadManifest();
        var application = manifest.Root?.Elements().SingleOrDefault(element => element.Name.LocalName == "application");

        Assert.NotNull(application);
        Assert.Equal("false", (string?)application!.Attribute(AndroidNamespace + "allowBackup"));
    }

    [Fact]
    public void Merged_manifest_внутренние_activity_service_receiver_exported_false()
    {
        var merged = LoadMergedManifest();
        var violations = new List<string>();

        foreach (var element in merged.Descendants().Where(element => element.Name.LocalName is "activity" or "service" or "receiver"))
        {
            var name = (string?)element.Attribute(AndroidNamespace + "name") ?? "<без name>";
            if (name.EndsWith("MainActivity", StringComparison.Ordinal))
            {
                continue;
            }

            var exported = (string?)element.Attribute(AndroidNamespace + "exported");
            if (!string.Equals(exported, "false", StringComparison.Ordinal))
            {
                violations.Add($"{element.Name.LocalName} {name}: exported={exported ?? "<нет>"}");
            }
        }

        Assert.True(
            violations.Count == 0,
            "Внутренние activity/service/receiver должны иметь exported=false: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void Merged_manifest_MainActivity_exported_true_и_launcher_intent_filter()
    {
        var merged = LoadMergedManifest();
        var mainActivity = merged.Descendants()
            .SingleOrDefault(element => element.Name.LocalName == "activity"
                && ((string?)element.Attribute(AndroidNamespace + "name"))?.EndsWith("MainActivity", StringComparison.Ordinal) == true);

        Assert.NotNull(mainActivity);
        Assert.Equal("true", (string?)mainActivity!.Attribute(AndroidNamespace + "exported"));
        var intentFilter = mainActivity.Elements().SingleOrDefault(element => element.Name.LocalName == "intent-filter");
        Assert.NotNull(intentFilter);
        Assert.Contains(
            intentFilter!.Elements(),
            element => element.Name.LocalName == "action"
                && string.Equals((string?)element.Attribute(AndroidNamespace + "name"), "android.intent.action.MAIN", StringComparison.Ordinal));
        Assert.Contains(
            intentFilter.Elements(),
            element => element.Name.LocalName == "category"
                && string.Equals((string?)element.Attribute(AndroidNamespace + "name"), "android.intent.category.LAUNCHER", StringComparison.Ordinal));
    }

    [Fact]
    public void Merged_manifest_usesCleartextTraffic_не_включён()
    {
        var merged = LoadMergedManifest();
        var application = merged.Root?.Elements().SingleOrDefault(element => element.Name.LocalName == "application");

        Assert.NotNull(application);
        // Атрибут отсутствует — допустимо; присутствует — обязан быть не true.
        Assert.NotEqual("true", (string?)application!.Attribute(AndroidNamespace + "usesCleartextTraffic"));
    }

    [Fact]
    public void Merged_manifest_targetSdkVersion_присутствует_и_согласован()
    {
        var merged = LoadMergedManifest();
        var usesSdk = merged.Root?.Elements().SingleOrDefault(element => element.Name.LocalName == "uses-sdk");

        Assert.NotNull(usesSdk);
        var targetSdkText = (string?)usesSdk!.Attribute(AndroidNamespace + "targetSdkVersion");
        Assert.False(string.IsNullOrWhiteSpace(targetSdkText), "Merged manifest не содержит targetSdkVersion.");
        Assert.True(int.TryParse(targetSdkText, out var targetSdk), $"targetSdkVersion не число: '{targetSdkText}'.");

        // .NET for Android ([TargetFramework] net10.0-android) выставляет targetSdk 36.
        Assert.True(targetSdk >= 36, $"Ожидался targetSdkVersion >= 36, фактически {targetSdk}.");

        var minSdkText = (string?)usesSdk.Attribute(AndroidNamespace + "minSdkVersion");
        Assert.Equal("24", minSdkText);
    }

    private static XDocument LoadMergedManifest()
    {
        var candidates = new[]
        {
            "src/BabyMonitor.App/obj/Debug/net10.0-android/AndroidManifest.xml",
            "src/BabyMonitor.App/obj/Release/net10.0-android/AndroidManifest.xml",
        }
        .Select(relative => ArchitectureTestSupport.GetPathFromRoot(relative))
        .Where(File.Exists)
        .ToArray();
        Assert.True(candidates.Length > 0, "Merged AndroidManifest.xml не найден: architecture test требует предварительного build.");

        // Предпочитаем Release, если он есть; иначе Debug.
        var preferred = candidates.FirstOrDefault(path => path.Contains($"{Path.DirectorySeparatorChar}Release{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            ?? candidates[0];
        return XDocument.Load(preferred);
    }

    private static XDocument LoadManifest() =>
        XDocument.Load(ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/AndroidManifest.xml"));

    private static List<string> ReadPermissions(XDocument manifest) =>
        manifest.Descendants()
            .Where(element => element.Name.LocalName == "uses-permission")
            .Select(element => (string?)element.Attribute(AndroidNamespace + "name"))
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name!)
            .ToList();
}
