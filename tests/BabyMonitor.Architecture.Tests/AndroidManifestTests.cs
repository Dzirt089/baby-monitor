using System.Globalization;
using System.Text.RegularExpressions;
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
        "android.permission.WAKE_LOCK",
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
    public void Manifest_не_содержит_запрещённые_audio_permissions()
    {
        var permissions = ReadPermissions(LoadManifest());

        var forbidden = permissions.Intersect(ForbiddenPermissions, StringComparer.Ordinal).ToList();

        Assert.True(
            forbidden.Count == 0,
            "Discovery не должен добавлять forbidden audio permissions: " + ArchitectureTestSupport.FormatList(forbidden));
    }

    [Fact]
    public void Новые_Activity_настроек_и_мастера_объявлены_Exported_false_без_новых_permissions()
    {
        var manifest = LoadManifest();
        var permissions = ReadPermissions(manifest);

        foreach (var forbidden in new[]
        {
            "android.permission.REQUEST_IGNORE_BATTERY_OPTIMIZATIONS",
            "android.permission.RECEIVE_BOOT_COMPLETED",
            "android.permission.QUERY_ALL_PACKAGES",
            "android.permission.SCHEDULE_EXACT_ALARM",
            "android.permission.USE_EXACT_ALARM",
        })
        {
            Assert.DoesNotContain(forbidden, permissions, StringComparer.Ordinal);
        }

        var queries = manifest.Descendants()
            .Where(element => element.Name.LocalName == "queries")
            .ToList();
        Assert.True(
            queries.Count == 0,
            "AndroidManifest.xml: новые <queries> не нужны — явные component-intent не требуют resolveActivity.");

        var violations = new List<string>();
        foreach (var relativePath in new[]
        {
            "src/BabyMonitor.App/SettingsActivity.cs",
            "src/BabyMonitor.App/BatterySetupActivity.cs",
        })
        {
            var fullPath = ArchitectureTestSupport.GetPathFromRoot(relativePath);
            if (!File.Exists(fullPath))
            {
                violations.Add($"{relativePath}: файл не найден");
                continue;
            }

            var source = File.ReadAllText(fullPath);
            var attribute = Regex.Match(
                source,
                @"\[Activity\((?<args>.*?)\)\]",
                RegexOptions.CultureInvariant | RegexOptions.Singleline);
            if (!attribute.Success)
            {
                violations.Add($"{relativePath}: не найден атрибут [Activity(...)]");
                continue;
            }

            var args = attribute.Groups["args"].Value;
            if (!Regex.IsMatch(args, @"\bExported\s*=\s*false\b", RegexOptions.CultureInvariant))
            {
                violations.Add($"{relativePath}: в [Activity(...)] ожидалось Exported = false, фактически {{{args.Trim()}}}");
            }
        }

        Assert.True(
            violations.Count == 0,
            "Новые внутренние Activity должны объявляться с [Activity(..., Exported = false)]: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void Runtime_ветка_Parent_не_запрашивает_RECORD_AUDIO()
    {
        var hostPath = "src/BabyMonitor.Platform.Android/ForegroundServices/AndroidForegroundSessionHost.cs";
        var hostSource = File.ReadAllText(ArchitectureTestSupport.GetPathFromRoot(hostPath));
        var masked = CSharpSourceScanner.Scan(hostSource).MaskedSource;
        var callToken = "_microphonePermission.EnsureGrantedAsync";
        var callIndexes = FindAllOccurrences(masked, callToken);
        Assert.NotEmpty(callIndexes);

        foreach (var callIndex in callIndexes)
        {
            var branchIndex = masked.LastIndexOf("if (role is DeviceRole.Child)", callIndex, StringComparison.Ordinal);
            Assert.True(
                branchIndex >= 0,
                "Запрос RECORD_AUDIO в AndroidForegroundSessionHost должен находиться внутри ветки Child.");
            var openBrace = masked.IndexOf('{', branchIndex);
            Assert.True(openBrace >= 0, "Не найдено тело ветки Child в AndroidForegroundSessionHost.");
            var closeBrace = CSharpSourceScanner.FindMatching(masked, openBrace, '{', '}');
            Assert.True(
                closeBrace > openBrace && callIndex > openBrace && callIndex < closeBrace,
                "AndroidForegroundSessionHost не должен запрашивать RECORD_AUDIO вне ветки DeviceRole.Child: Parent не открывает микрофон.");
        }

        var servicePath = "src/BabyMonitor.Platform.Android/ForegroundServices/MonitoringForegroundService.cs";
        var serviceSource = File.ReadAllText(ArchitectureTestSupport.GetPathFromRoot(servicePath));
        Assert.Contains("role is DeviceRole.Child", serviceSource, StringComparison.Ordinal);
        Assert.Contains("? ForegroundService.TypeMicrophone", serviceSource, StringComparison.Ordinal);
        Assert.Contains(": ForegroundService.TypeMediaPlayback", serviceSource, StringComparison.Ordinal);
    }

    [Fact]
    public void Merged_manifest_объявляет_foreground_service_с_типами_microphone_и_mediaPlayback()
    {
        var merged = LoadMergedManifest();
        var service = merged.Descendants()
            .Single(element => element.Name.LocalName == "service"
                && ((string?)element.Attribute(AndroidNamespace + "name"))?.EndsWith("MonitoringForegroundService", StringComparison.Ordinal) == true);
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
    public void Merged_manifest_явно_запрещает_cleartext_или_задаёт_безопасный_networkSecurityConfig()
    {
        var merged = LoadMergedManifest();
        var application = merged.Root?.Elements().SingleOrDefault(element => element.Name.LocalName == "application");
        Assert.NotNull(application);

        var usesCleartextTraffic = (string?)application!.Attribute(AndroidNamespace + "usesCleartextTraffic");
        var networkSecurityConfig = (string?)application.Attribute(AndroidNamespace + "networkSecurityConfig");
        var violations = new List<string>();

        if (string.Equals(usesCleartextTraffic, "true", StringComparison.Ordinal))
        {
            violations.Add("usesCleartextTraffic=\"true\" запрещён");
        }

        var hasSecureConfig = false;
        if (!string.IsNullOrWhiteSpace(networkSecurityConfig))
        {
            const string xmlPrefix = "@xml/";
            if (!networkSecurityConfig!.StartsWith(xmlPrefix, StringComparison.Ordinal))
            {
                violations.Add($"networkSecurityConfig='{networkSecurityConfig}' должен ссылаться на @xml/...");
            }
            else
            {
                var configName = networkSecurityConfig[xmlPrefix.Length..];
                var configPath = ArchitectureTestSupport.GetPathFromRoot($"src/BabyMonitor.App/Resources/xml/{configName}.xml");
                if (!File.Exists(configPath))
                {
                    violations.Add($"networkSecurityConfig ссылается на отсутствующий файл Resources/xml/{configName}.xml");
                }
                else
                {
                    var config = XDocument.Load(configPath);
                    var baseConfig = config.Root?.Elements().FirstOrDefault(element => element.Name.LocalName == "base-config");
                    var basePermitted = (string?)baseConfig?.Attribute("cleartextTrafficPermitted");
                    var domainAllowsCleartext = config.Descendants()
                        .Where(element => element.Name.LocalName == "domain-config")
                        .Any(element => string.Equals((string?)element.Attribute("cleartextTrafficPermitted"), "true", StringComparison.Ordinal));
                    hasSecureConfig = string.Equals(basePermitted, "false", StringComparison.Ordinal) && !domainAllowsCleartext;
                    if (!hasSecureConfig)
                    {
                        violations.Add("networkSecurityConfig должен задавать base-config cleartextTrafficPermitted=\"false\" и не разрешать cleartext в domain-config");
                    }
                }
            }
        }

        if (!string.Equals(usesCleartextTraffic, "false", StringComparison.Ordinal) && !hasSecureConfig)
        {
            violations.Add("нужен явный запрет cleartext: android:usesCleartextTraffic=\"false\" или безопасный networkSecurityConfig");
        }

        Assert.True(
            violations.Count == 0,
            "Merged manifest должен явно запрещать cleartext-трафик: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void Merged_manifest_provider_exported_false()
    {
        var merged = LoadMergedManifest();
        var providers = merged.Descendants().Where(element => element.Name.LocalName == "provider").ToList();
        Assert.NotEmpty(providers);

        var violations = providers
            .Where(provider => !string.Equals((string?)provider.Attribute(AndroidNamespace + "exported"), "false", StringComparison.Ordinal))
            .Select(provider =>
            {
                var name = (string?)provider.Attribute(AndroidNamespace + "name") ?? "<без name>";
                var exported = (string?)provider.Attribute(AndroidNamespace + "exported") ?? "<нет>";
                return $"{name}: exported={exported}";
            })
            .ToList();

        Assert.True(
            violations.Count == 0,
            "Все provider в merged manifest должны иметь exported=false: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void Merged_manifest_соответствует_текущей_версии_и_package()
    {
        var (merged, path) = LoadFreshMergedManifest();
        var (versionName, versionCode) = ReadExpectedVersion();

        Assert.Equal(versionName, (string?)merged.Root?.Attribute(AndroidNamespace + "versionName"));
        Assert.Equal(
            versionCode.ToString(CultureInfo.InvariantCulture),
            (string?)merged.Root?.Attribute(AndroidNamespace + "versionCode"));
        Assert.Equal(ReadApplicationId(), (string?)merged.Root?.Attribute("package"));
        Assert.True(File.Exists(path), $"Merged manifest не найден: {path}");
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

    private static XDocument LoadMergedManifest() => LoadFreshMergedManifest().Document;

    private static (XDocument Document, string Path) LoadFreshMergedManifest()
    {
        var candidates = new[]
        {
            "src/BabyMonitor.App/obj/Release/net10.0-android/AndroidManifest.xml",
            "src/BabyMonitor.App/obj/Debug/net10.0-android/AndroidManifest.xml",
        }
        .Select(relative => ArchitectureTestSupport.GetPathFromRoot(relative))
        .Where(File.Exists)
        .ToArray();
        Assert.True(candidates.Length > 0, "Merged AndroidManifest.xml не найден: architecture test требует предварительного build.");

        var (expectedVersionName, expectedVersionCode) = ReadExpectedVersion();
        var expectedVersionCodeText = expectedVersionCode.ToString(CultureInfo.InvariantCulture);
        var found = new List<(XDocument Document, string Path)>();

        foreach (var candidatePath in candidates)
        {
            var document = XDocument.Load(candidatePath);
            var versionName = (string?)document.Root?.Attribute(AndroidNamespace + "versionName");
            var versionCode = (string?)document.Root?.Attribute(AndroidNamespace + "versionCode");
            if (string.Equals(versionName, expectedVersionName, StringComparison.Ordinal)
                && string.Equals(versionCode, expectedVersionCodeText, StringComparison.Ordinal))
            {
                found.Add((document, candidatePath));
            }
        }

        Assert.True(
            found.Count > 0,
            $"Merged AndroidManifest.xml устарел: ожидалась версия '{expectedVersionName}' (versionCode {expectedVersionCodeText}), " +
            $"найдены только: {ArchitectureTestSupport.FormatList(candidates)}. Выполните build текущей версии.");
        return found[0];
    }

    private static (string VersionName, int VersionCode) ReadExpectedVersion()
    {
        var properties = ArchitectureTestSupport.LoadXml("Directory.Build.props");
        var major = ReadIntegerProperty(properties, "BabyMonitorVersionMajor");
        var minor = ReadIntegerProperty(properties, "BabyMonitorVersionMinor");
        var patch = ReadIntegerProperty(properties, "BabyMonitorVersionPatch");
        return ($"{major}.{minor}.{patch}", (major * 10000) + (minor * 100) + patch);
    }

    private static int ReadIntegerProperty(XDocument properties, string propertyName)
    {
        var text = properties.Descendants()
            .FirstOrDefault(element => element.Name.LocalName == propertyName)
            ?.Value.Trim();
        Assert.False(string.IsNullOrWhiteSpace(text), $"Directory.Build.props не содержит {propertyName}.");
        Assert.True(
            int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value),
            $"Directory.Build.props: {propertyName}='{text}' не является целым числом.");
        return value;
    }

    private static string ReadApplicationId()
    {
        var project = ArchitectureTestSupport.LoadXml("src/BabyMonitor.App/BabyMonitor.App.csproj");
        var applicationId = project.Descendants()
            .FirstOrDefault(element => element.Name.LocalName == "ApplicationId")
            ?.Value.Trim();
        Assert.False(string.IsNullOrWhiteSpace(applicationId), "BabyMonitor.App.csproj не содержит ApplicationId.");
        return applicationId!;
    }

    private static List<int> FindAllOccurrences(string source, string token)
    {
        var indexes = new List<int>();
        var index = 0;
        while (index < source.Length)
        {
            var found = source.IndexOf(token, index, StringComparison.Ordinal);
            if (found < 0)
            {
                break;
            }

            indexes.Add(found);
            index = found + token.Length;
        }

        return indexes;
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
