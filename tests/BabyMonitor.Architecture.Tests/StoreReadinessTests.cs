namespace BabyMonitor.Architecture.Tests;

/// <summary>
/// Phase 3 «Release readiness & distribution»: guard-тесты обязательных store-документов,
/// честного owner-gated статуса 008 и release workflow, который собирает AAB, но не публикует его.
/// </summary>
public sealed class StoreReadinessTests
{
    private static readonly string[] RequiredStoreDocuments =
    [
        "docs/legal/privacy-policy-ru.md",
        "docs/legal/terms-and-disclaimer-ru.md",
        "docs/store/README.md",
        "docs/store/listing-ru.md",
        "docs/store/data-safety-ru.md",
        "docs/store/assets-checklist.md",
        "docs/operations/store-release-runbook.md",
        "docs/operations/008-exit-report.md",
    ];

    private static readonly string[] PrivacyPolicyMarkers =
    [
        "не записывается",
        "не отправляется",
        "не передаётся",
        "аналитик",
        "реклам",
        "аккаунт",
        "SharedPreferences",
        "GitHub Releases",
        "GitHub Issues",
        "не является медицинским изделием",
        "allowBackup",
        "кэш",
    ];

    private static readonly string[] DataSafetyMarkers =
    [
        "No data collected",
        "No data shared",
        "RECORD_AUDIO",
        "CAMERA",
        "POST_NOTIFICATIONS",
        "FOREGROUND_SERVICE_MICROPHONE",
        "FOREGROUND_SERVICE_MEDIA_PLAYBACK",
        "REQUEST_INSTALL_PACKAGES",
        "GitHub Releases",
        "кэш",
    ];

    private static readonly string[] ListingMarkers =
    [
        "Название",
        "Короткое описание",
        "Полное описание",
        "Категория",
        "Privacy",
        "GitHub Issues",
    ];

    private static readonly string[] ExitReportMarkers =
    [
        "owner-gated",
        "SIPSorcery",
        "REQUEST_INSTALL_PACKAGES",
        "Play App Signing",
    ];

    private static readonly string[] ReadmeLinks =
    [
        "docs/legal/privacy-policy-ru.md",
        "docs/store/README.md",
        "docs/operations/store-release-runbook.md",
    ];

    [Fact]
    public void Обязательные_store_документы_существуют()
    {
        var violations = new List<string>();

        foreach (var relativePath in RequiredStoreDocuments)
        {
            var fullPath = ArchitectureTestSupport.GetPathFromRoot(relativePath);
            if (!File.Exists(fullPath))
            {
                violations.Add($"{relativePath}: файл не найден");
                continue;
            }

            if (new FileInfo(fullPath).Length == 0)
            {
                violations.Add($"{relativePath}: файл пустой");
            }
        }

        Assert.True(
            violations.Count == 0,
            "Обязательные store-документы должны существовать и быть непустыми: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void Privacy_policy_содержит_ключевые_факты()
    {
        const string relativePath = "docs/legal/privacy-policy-ru.md";
        var text = ReadRequiredDocument(relativePath);

        var missing = PrivacyPolicyMarkers
            .Where(marker => !text.Contains(marker, StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.True(
            missing.Count == 0,
            $"{relativePath}: отсутствуют ключевые маркеры: {ArchitectureTestSupport.FormatList(missing)}");
    }

    [Fact]
    public void Data_safety_описывает_разрешения_и_риски()
    {
        const string relativePath = "docs/store/data-safety-ru.md";
        var text = ReadRequiredDocument(relativePath);

        var missing = DataSafetyMarkers
            .Where(marker => !text.Contains(marker, StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.True(
            missing.Count == 0,
            $"{relativePath}: отсутствуют ключевые маркеры Data Safety: {ArchitectureTestSupport.FormatList(missing)}");
    }

    [Fact]
    public void Store_listing_и_assets_чеклист_содержат_обязательные_поля()
    {
        var violations = new List<string>();

        const string listingPath = "docs/store/listing-ru.md";
        var listing = ReadRequiredDocument(listingPath);
        foreach (var marker in ListingMarkers)
        {
            if (!listing.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                violations.Add($"{listingPath}: «{marker}»");
            }
        }

        const string assetsPath = "docs/store/assets-checklist.md";
        var assets = ReadRequiredDocument(assetsPath);
        foreach (var marker in new[] { "512", "feature graphic", "скриншот" })
        {
            if (!assets.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                violations.Add($"{assetsPath}: «{marker}»");
            }
        }

        var hasFeatureGraphicSize =
            assets.Contains("1024×500", StringComparison.OrdinalIgnoreCase)
            || assets.Contains("1024x500", StringComparison.OrdinalIgnoreCase);
        if (!hasFeatureGraphicSize)
        {
            violations.Add($"{assetsPath}: «1024×500» / «1024x500»");
        }

        const string storeReadmePath = "docs/store/README.md";
        var storeReadme = ReadRequiredDocument(storeReadmePath);
        foreach (var marker in new[] { "minSdk", "targetSdk", "Content rating" })
        {
            if (!storeReadme.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                violations.Add($"{storeReadmePath}: «{marker}»");
            }
        }

        Assert.True(
            violations.Count == 0,
            "Store listing и assets checklist должны содержать обязательные поля: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void README_и_008_не_скрывают_owner_gated_статус()
    {
        var violations = new List<string>();

        var readme = ReadRequiredDocument("README.md");
        foreach (var link in ReadmeLinks)
        {
            if (!readme.Contains(link, StringComparison.Ordinal))
            {
                violations.Add($"README.md: нет ссылки на {link}");
            }
        }

        const string tasksPath = ".specify/specs/008-release-readiness/tasks.md";
        var tasks = ReadRequiredDocument(tasksPath);
        foreach (var expected in new[] { "- [-] T010", "- [-] T011" })
        {
            if (!tasks.Contains(expected, StringComparison.Ordinal))
            {
                violations.Add($"{tasksPath}: отсутствует заблокированная строка «{expected}»");
            }
        }

        foreach (var closed in new[] { "- [x] T010", "- [x] T011" })
        {
            if (tasks.Contains(closed, StringComparison.Ordinal))
            {
                violations.Add($"{tasksPath}: owner-gated задача закрыта фиктивно «{closed}»");
            }
        }

        const string specPath = ".specify/specs/008-release-readiness/spec.md";
        var spec = ReadRequiredDocument(specPath);
        foreach (var open in new[] { "- [ ] AC-006", "- [ ] AC-009" })
        {
            if (!spec.Contains(open, StringComparison.Ordinal))
            {
                violations.Add($"{specPath}: отсутствует открытый критерий «{open}»");
            }
        }

        foreach (var closed in new[] { "- [x] AC-006", "- [x] AC-009" })
        {
            if (spec.Contains(closed, StringComparison.Ordinal))
            {
                violations.Add($"{specPath}: критерий закрыт фиктивно «{closed}»");
            }
        }

        const string exitReportPath = "docs/operations/008-exit-report.md";
        var exitReport = ReadRequiredDocument(exitReportPath);
        foreach (var marker in ExitReportMarkers)
        {
            if (!exitReport.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                violations.Add($"{exitReportPath}: «{marker}»");
            }
        }

        const string taskPath = "02-с-нуля/TASK.md";
        var task = ReadRequiredDocument(taskPath);
        foreach (var marker in new[]
        {
            "Что осталось на другой машине",
            "docs/operations/008-exit-report.md",
            ".specify/specs/008-release-readiness/tasks.md",
        })
        {
            if (!task.Contains(marker, StringComparison.Ordinal))
            {
                violations.Add($"{taskPath}: «{marker}»");
            }
        }

        Assert.True(
            violations.Count == 0,
            "README и 008 не должны скрывать owner-gated статус: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void Release_workflow_собирает_AAB_и_не_публикует_его_в_релиз()
    {
        const string workflowPath = ".github/workflows/release.yml";
        var workflow = ReadRequiredDocument(workflowPath);
        var violations = new List<string>();

        var dryRunBlock = FindStepBlock(workflow, "Publish unsigned dry-run AAB");
        if (dryRunBlock is null)
        {
            violations.Add("нет шага «Publish unsigned dry-run AAB»");
        }
        else
        {
            foreach (var marker in new[]
            {
                "workflow_dispatch",
                "AndroidPackageFormat=aab",
                "AndroidKeyStore=false",
                "artifacts/dry-run-aab",
                "*-Signed.aab",
            })
            {
                if (!dryRunBlock.Contains(marker, StringComparison.Ordinal))
                {
                    violations.Add($"dry-run AAB: нет «{marker}»");
                }
            }
        }

        if (!workflow.Contains("release-dry-run-aab", StringComparison.Ordinal))
        {
            violations.Add("dry-run AAB: нет artifact «release-dry-run-aab»");
        }

        var signedBlock = FindStepBlock(workflow, "Publish signed store AAB");
        if (signedBlock is null)
        {
            violations.Add("нет шага «Publish signed store AAB»");
        }
        else
        {
            foreach (var marker in new[]
            {
                "AndroidPackageFormat=aab",
                "AndroidKeyStore=true",
                "artifacts/store-aab",
                "*-Signed.aab",
                "jarsigner",
                "app-release.aab.sha256",
                "jar verified",
            })
            {
                if (!signedBlock.Contains(marker, StringComparison.Ordinal))
                {
                    violations.Add($"signed store AAB: нет «{marker}»");
                }
            }

            if (signedBlock.Contains("jarsigner -verify -strict", StringComparison.Ordinal))
            {
                violations.Add("signed store AAB: jarsigner -verify -strict отклоняет self-signed Android-сертификат");
            }
        }

        if (!workflow.Contains("store-aab", StringComparison.Ordinal))
        {
            violations.Add("signed store AAB: нет artifact «store-aab»");
        }

        var uploadBlock = FindStepBlock(workflow, "Upload store AAB");
        if (uploadBlock is null)
        {
            violations.Add("нет шага «Upload store AAB»");
        }
        else if (!uploadBlock.Contains("artifacts/store-aab/*-Signed.aab", StringComparison.Ordinal))
        {
            violations.Add("Upload store AAB: должен загружать только artifacts/store-aab/*-Signed.aab");
        }

        var releaseBlock = FindRange(workflow, "name: Create GitHub Release", "name: Remove temporary signing keystore");
        if (releaseBlock is null)
        {
            violations.Add("не найден блок шага Create GitHub Release до Remove temporary signing keystore");
        }
        else
        {
            if (releaseBlock.Contains(".aab", StringComparison.Ordinal))
            {
                violations.Add("Create GitHub Release: не должен упоминать .aab");
            }

            if (releaseBlock.Contains("store-aab", StringComparison.Ordinal))
            {
                violations.Add("Create GitHub Release: не должен упоминать store-aab");
            }
        }

        var manifestBlock = FindStepBlock(workflow, "Generate update manifest");
        if (manifestBlock is null)
        {
            violations.Add("нет шага «Generate update manifest»");
        }
        else
        {
            if (!manifestBlock.Contains("update-manifest.json", StringComparison.Ordinal))
            {
                violations.Add("Generate update manifest: нет «update-manifest.json»");
            }

            if (!manifestBlock.Contains("apkAssetName", StringComparison.Ordinal))
            {
                violations.Add("Generate update manifest: нет «apkAssetName»");
            }
        }

        Assert.True(
            violations.Count == 0,
            "Release workflow должен собирать AAB (dry-run и signed) и не публиковать его в GitHub Release: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    private static string ReadRequiredDocument(string relativePath)
    {
        var fullPath = ArchitectureTestSupport.GetPathFromRoot(relativePath);
        Assert.True(File.Exists(fullPath), $"Файл не найден: {relativePath}.");
        return File.ReadAllText(fullPath);
    }

    /// <summary>Текст шага workflow от строки «- name: {stepName}» до следующего «- name:».</summary>
    private static string? FindStepBlock(string workflow, string stepName)
    {
        var normalized = workflow.Replace("\r\n", "\n", StringComparison.Ordinal);
        var startMarker = $"- name: {stepName}";
        var start = normalized.IndexOf(startMarker, StringComparison.Ordinal);
        if (start < 0)
        {
            return null;
        }

        var next = normalized.IndexOf("\n      - name:", start + startMarker.Length, StringComparison.Ordinal);
        return next < 0 ? normalized[start..] : normalized[start..next];
    }

    /// <summary>Фрагмент workflow от startMarker до строки, содержащей endMarker.</summary>
    private static string? FindRange(string workflow, string startMarker, string endMarker)
    {
        var normalized = workflow.Replace("\r\n", "\n", StringComparison.Ordinal);
        var start = normalized.IndexOf(startMarker, StringComparison.Ordinal);
        if (start < 0)
        {
            return null;
        }

        var end = normalized.IndexOf(endMarker, start + startMarker.Length, StringComparison.Ordinal);
        return end < 0 ? normalized[start..] : normalized[start..end];
    }
}
