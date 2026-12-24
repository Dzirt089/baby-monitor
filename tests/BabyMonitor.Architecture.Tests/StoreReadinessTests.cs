using System.Text.RegularExpressions;
using System.Xml.Linq;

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
    public void Data_safety_таблица_и_политика_покрывают_все_permissions_манифеста()
    {
        const string manifestRelativePath = "src/BabyMonitor.App/AndroidManifest.xml";
        var manifest = ArchitectureTestSupport.LoadXml(manifestRelativePath);
        var androidNamespace = XNamespace.Get("http://schemas.android.com/apk/res/android");
        var permissions = manifest.Descendants()
            .Where(element => element.Name.LocalName == "uses-permission")
            .Select(element => (string?)element.Attribute(androidNamespace + "name"))
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name!.Split('.').Last())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();

        Assert.NotEmpty(permissions);

        const string dataSafetyPath = "docs/store/data-safety-ru.md";
        var dataSafety = ReadRequiredDocument(dataSafetyPath);
        var tableLines = dataSafety
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split('\n')
            .Where(line => line.TrimStart().StartsWith('|'))
            .ToList();
        var tableText = string.Join("\n", tableLines);
        var missingInTable = permissions
            .Where(permission => !Regex.IsMatch(
                tableText,
                $@"`{Regex.Escape(permission)}`",
                RegexOptions.CultureInvariant))
            .ToList();

        const string privacyPath = "docs/legal/privacy-policy-ru.md";
        var privacy = ReadRequiredDocument(privacyPath);
        var missingInPrivacy = permissions
            .Where(permission => !Regex.IsMatch(
                privacy,
                $@"(?<![A-Z0-9_]){Regex.Escape(permission)}(?![A-Z0-9_])",
                RegexOptions.CultureInvariant))
            .ToList();

        var violations = new List<string>();
        if (missingInTable.Count > 0)
        {
            violations.Add($"{dataSafetyPath}: таблица разрешений не упоминает {ArchitectureTestSupport.FormatList(missingInTable)}");
        }

        if (missingInPrivacy.Count > 0)
        {
            violations.Add($"{privacyPath}: раздел о разрешениях не упоминает {ArchitectureTestSupport.FormatList(missingInPrivacy)}");
        }

        Assert.True(
            violations.Count == 0,
            $"Таблица Data Safety и политика должны покрывать все permissions из {manifestRelativePath} " +
            $"({ArchitectureTestSupport.FormatList(permissions)}): " +
            ArchitectureTestSupport.FormatList(violations));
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

    [Fact]
    public void Release_workflow_пинит_ожидаемый_сертификат_подписи_APK_и_AAB()
    {
        const string workflowPath = ".github/workflows/release.yml";
        var workflow = ReadRequiredDocument(workflowPath);
        var violations = new List<string>();
        const string certificateVariablePattern = "(CERT|CERTIFICATE|SIGNING|FINGERPRINT|SHA|DN)";

        foreach (var (stepName, label) in new[]
                 {
                     ("Verify APK metadata and signing certificate", "signed APK"),
                     ("Publish signed store AAB", "signed AAB"),
                 })
        {
            var block = FindStepBlock(workflow, stepName);
            if (block is null)
            {
                violations.Add($"нет шага «{stepName}»");
                continue;
            }

            var envMatch = Regex.Match(
                block,
                @"^\s*(?<env>EXPECTED_[A-Z0-9_]+)\s*:\s*\$\{\{\s*vars\.(?<repo>[A-Za-z0-9_]+)\s*\}\}",
                RegexOptions.Multiline);
            if (!envMatch.Success)
            {
                violations.Add($"{label}: нет env EXPECTED_* с ожидаемым сертификатом из vars.*");
            }
            else if (!Regex.IsMatch(
                         envMatch.Groups["repo"].Value,
                         certificateVariablePattern,
                         RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                violations.Add($"{label}: repo variable в EXPECTED_* не похожа на сертификат подписи");
            }

            var script = ExtractRunScript(block);
            if (script is null)
            {
                violations.Add($"{label}: нет исполняемого run-скрипта");
                continue;
            }

            var executableScript = RemoveCommentLines(script);
            if (!TryFindDigestExtraction(executableScript, out var digestVariable))
            {
                violations.Add(
                    $"{label}: в исполняемой части нет извлечения SHA-256 digest сертификата " +
                    "(присваивание из CERT_INFO/print-certs/keytool/apksigner с SHA-256 и sed/grep/awk/cut)");
                continue;
            }

            if (!TryFindExpectedComparison(
                    executableScript,
                    digestVariable,
                    out var expectedVariable,
                    out var comparisonIndex))
            {
                violations.Add(
                    $"{label}: нет сравнения извлечённого digest «{digestVariable}» с EXPECTED_* " +
                    "(например [ \"$VAR\" != \"$EXPECTED_*\" ])");
                continue;
            }

            if (envMatch.Success)
            {
                var envVariable = envMatch.Groups["env"].Value;
                var expectedDerivedFromEnv = string.Equals(expectedVariable, envVariable, StringComparison.Ordinal)
                    || Regex.IsMatch(
                        executableScript,
                        $@"(?m)^\s*{Regex.Escape(expectedVariable)}\s*=[^\n]*\b{Regex.Escape(envVariable)}\b");
                if (!expectedDerivedFromEnv)
                {
                    violations.Add(
                        $"{label}: {expectedVariable} не берётся из env {envVariable} (ожидание не привязано к vars.*)");
                }
            }

            var tail = executableScript[comparisonIndex..];
            var exitWindow = tail.Length > 500 ? tail[..500] : tail;
            if (!Regex.IsMatch(exitWindow, @"\bexit\s+1\b", RegexOptions.CultureInvariant))
            {
                violations.Add($"{label}: при несовпадении digest с EXPECTED_* нет отказа (exit 1)");
            }
        }

        Assert.True(
            violations.Count == 0,
            "Release workflow должен фактически извлекать SHA-256 сертификата и сравнивать его с EXPECTED_* " +
            "в исполняемых шагах APK и AAB: " + ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void Release_workflow_проверяет_метаданные_AAB_и_единственность_signed_APK_AAB()
    {
        const string workflowPath = ".github/workflows/release.yml";
        var workflow = ReadRequiredDocument(workflowPath);
        var violations = new List<string>();

        var apkBlock = FindStepBlock(workflow, "Verify APK metadata and signing certificate");
        if (apkBlock is null)
        {
            violations.Add("нет шага «Verify APK metadata and signing certificate»");
        }
        else
        {
            if (!HasSingleSignedArtifactGuard(apkBlock, "*-Signed.apk"))
            {
                violations.Add("signed APK: нет проверки, что найден ровно один *-Signed.apk");
            }

            if (!ChecksApkMetadata(apkBlock))
            {
                violations.Add("signed APK: нет проверки packageId/versionCode/versionName против VERSION/VERSION_CODE/ApplicationId");
            }
        }

        var aabBlock = FindStepBlock(workflow, "Publish signed store AAB");
        if (aabBlock is null)
        {
            violations.Add("нет шага «Publish signed store AAB»");
        }
        else
        {
            if (!HasSingleSignedArtifactGuard(aabBlock, "*-Signed.aab"))
            {
                violations.Add("signed AAB: нет проверки, что найден ровно один *-Signed.aab");
            }

            if (!ChecksAabMetadata(aabBlock))
            {
                violations.Add("signed AAB: нет проверки packageId/versionCode/versionName метаданных AAB против VERSION/VERSION_CODE/ApplicationId");
            }
        }

        Assert.True(
            violations.Count == 0,
            "Release workflow должен проверять метаданные AAB и единственность signed APK/AAB: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void Release_workflow_разбирает_вывод_apksigner_как_старого_так_и_V3_формата()
    {
        const string workflowPath = ".github/workflows/release.yml";
        var workflow = ReadRequiredDocument(workflowPath);
        var apkBlock = FindStepBlock(workflow, "Verify APK metadata and signing certificate");
        Assert.NotNull(apkBlock);
        var script = ExtractRunScript(apkBlock);
        Assert.NotNull(script);
        var lines = script.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

        var countLine = lines.FirstOrDefault(line =>
            line.Contains("SIGNER_COUNT=", StringComparison.Ordinal));
        Assert.NotNull(countLine);
        var patternMatch = Regex.Match(countLine, @"grep\s+-cE\s+'(?<pattern>[^']+)'");
        Assert.True(
            patternMatch.Success,
            "SIGNER_COUNT должен использовать grep -cE с regex в одинарных кавычках.");
        var pattern = patternMatch.Groups["pattern"].Value;
        const string oldOutput =
            "Signer #1 certificate DN: CN=Baby Monitor Release, C=RU\n" +
            "Signer #1 certificate SHA-256 digest: 7704f4decb3c05946105b709c5aae5835f8083aaa772126de964542459688792";
        const string v3Output =
            "V3.0 Signer: certificate DN: CN=Baby Monitor Release, C=RU\n" +
            "V3.0 Signer: certificate SHA-256 digest: 7704f4decb3c05946105b709c5aae5835f8083aaa772126de964542459688792";
        Assert.Single(Regex.Matches(oldOutput, pattern, RegexOptions.Multiline).Cast<Match>());
        Assert.Single(Regex.Matches(v3Output, pattern, RegexOptions.Multiline).Cast<Match>());

        var dnLine = lines.FirstOrDefault(line =>
            line.Contains("CERT_DN=", StringComparison.Ordinal));
        var shaLine = lines.FirstOrDefault(line =>
            line.Contains("CERT_SHA256=", StringComparison.Ordinal));
        Assert.NotNull(dnLine);
        Assert.NotNull(shaLine);
        Assert.Contains("certificate DN:", dnLine, StringComparison.Ordinal);
        Assert.Contains("certificate SHA-256 digest:", shaLine, StringComparison.Ordinal);
        Assert.DoesNotContain("'^Signer #", dnLine, StringComparison.Ordinal);
        Assert.DoesNotContain("'^Signer #", shaLine, StringComparison.Ordinal);
    }

    [Fact]
    public void CI_запускает_все_тестовые_проекты_и_явно_фиксирует_область_coverage()
    {
        const string workflowPath = ".github/workflows/ci.yml";
        var workflow = ReadRequiredDocument(workflowPath);
        var violations = new List<string>();

        foreach (var projectName in GetTestProjectNames())
        {
            var relativeProjectPath = $"tests/{projectName}/{projectName}.csproj";
            if (!workflow.Contains(relativeProjectPath, StringComparison.Ordinal))
            {
                violations.Add($"нет запуска тестов {relativeProjectPath}");
                continue;
            }

            var stepBlock = FindTestStepBlock(workflow, projectName);
            if (stepBlock is null || !stepBlock.Contains("--collect \"XPlat Code Coverage\"", StringComparison.Ordinal))
            {
                violations.Add($"{projectName}: тесты запускаются без --collect \"XPlat Code Coverage\"");
            }
        }

        var reportGeneratorLines = workflow
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split('\n')
            .Where(line => line.Contains("reportgenerator", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var hasSummaryAndThreshold =
            workflow.Contains("Summary.txt", StringComparison.Ordinal)
            && Regex.IsMatch(workflow, @"<\s*60\b", RegexOptions.CultureInvariant);
        if (reportGeneratorLines.Count == 0 || !hasSummaryAndThreshold)
        {
            violations.Add("нет сводки ReportGenerator и порога line coverage 60%");
        }
        else
        {
            var requiredFilters = new[]
            {
                "-assemblyfilters",
                @"+^BabyMonitor\.Domain$",
                @"+^BabyMonitor\.Application$",
                @"+^BabyMonitor\.Infrastructure$",
                @"-^BabyMonitor\.App$",
                @"-^BabyMonitor\.Platform\.Android$",
                "TestResults/**/coverage.cobertura.xml",
            };
            var command = reportGeneratorLines.FirstOrDefault(line =>
                Regex.IsMatch(
                    line,
                    @"reportgenerator\s+",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
            if (command is null)
            {
                violations.Add("нет команды reportgenerator");
            }
            else
            {
                foreach (var filter in requiredFilters)
                {
                    if (!command.Contains(filter, StringComparison.Ordinal))
                    {
                        violations.Add($"reportgenerator: нет явного фильтра/пути «{filter}»");
                    }
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            "CI должен запускать все тестовые проекты, собирать покрытие и явно фиксировать его область: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void Release_verify_имеет_реальный_coverage_gate_и_запускает_все_тесты()
    {
        const string workflowPath = ".github/workflows/release.yml";
        var workflow = ReadRequiredDocument(workflowPath);
        var verifyJob = FindRange(workflow, "  verify:\n", "  release:\n");
        Assert.NotNull(verifyJob);
        if (verifyJob is null)
        {
            return;
        }

        // Комментарии в workflow не должны засчитываться как исполняемая проверка покрытия.
        var executableVerify = RemoveCommentLines(verifyJob);
        var violations = new List<string>();
        foreach (var projectName in GetTestProjectNames())
        {
            var relativeProjectPath = $"tests/{projectName}/{projectName}.csproj";
            if (!executableVerify.Contains(relativeProjectPath, StringComparison.Ordinal))
            {
                violations.Add($"verify job не запускает тесты {relativeProjectPath}");
                continue;
            }

            var stepBlock = FindTestStepBlock(workflow, projectName);
            if (stepBlock is null
                || !RemoveCommentLines(stepBlock).Contains("--collect \"XPlat Code Coverage\"", StringComparison.Ordinal))
            {
                violations.Add($"verify job: тесты {projectName} запускаются без --collect \"XPlat Code Coverage\"");
            }
        }

        var reportLine = executableVerify
            .Split('\n')
            .FirstOrDefault(line => Regex.IsMatch(
                line,
                @"reportgenerator\s+",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
        if (reportLine is null)
        {
            violations.Add("verify job не запускает reportgenerator в исполняемой части");
        }
        else
        {
            foreach (var marker in new[]
                     {
                         "-reports:TestResults/**/coverage.cobertura.xml",
                         "-reporttypes:TextSummary",
                         "-targetdir:coverage",
                         "-assemblyfilters",
                         @"+^BabyMonitor\.Domain$",
                         @"+^BabyMonitor\.Application$",
                         @"+^BabyMonitor\.Infrastructure$",
                         @"-^BabyMonitor\.App$",
                         @"-^BabyMonitor\.Platform\.Android$",
                     })
            {
                if (!reportLine.Contains(marker, StringComparison.Ordinal))
                {
                    violations.Add($"reportgenerator: нет «{marker}»");
                }
            }
        }

        if (!executableVerify.Contains("coverage/Summary.txt", StringComparison.Ordinal)
            || !executableVerify.Contains("Line coverage", StringComparison.Ordinal)
            || !Regex.IsMatch(executableVerify, @"<\s*60\b", RegexOptions.CultureInvariant)
            || !Regex.IsMatch(executableVerify, @"\bexit\s+1\b", RegexOptions.CultureInvariant))
        {
            violations.Add("verify job не проверяет порог line coverage 60% по coverage/Summary.txt с отказом (exit 1)");
        }

        Assert.True(
            violations.Count == 0,
            "Release verify должен собирать покрытие, строить сводку и реально проверять порог 60%: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void Release_workflow_валидирует_тег_против_props_и_main_с_токеном()
    {
        const string workflowPath = ".github/workflows/release.yml";
        var workflow = ReadRequiredDocument(workflowPath);
        var validateBlocks = FindStepBlocks(workflow, "Validate SemVer tag and version metadata");
        var violations = new List<string>();

        if (validateBlocks.Count < 2)
        {
            violations.Add($"ожидались validate-шаги в verify и release, найдено {validateBlocks.Count}");
        }

        foreach (var block in validateBlocks)
        {
            foreach (var marker in new[]
                     {
                         "Directory.Build.props",
                         "BabyMonitorVersionMajor",
                         "BabyMonitorVersionMinor",
                         "BabyMonitorVersionPatch",
                         "git merge-base --is-ancestor",
                         "refs/remotes/origin/main",
                         "GITHUB_TOKEN",
                         "http.extraheader",
                         "fetch --no-tags origin +refs/heads/main:refs/remotes/origin/main",
                         "exit 1",
                     })
            {
                if (!block.Contains(marker, StringComparison.Ordinal))
                {
                    violations.Add($"validate: нет «{marker}»");
                }
            }
        }

        if (!workflow.Contains("if: startsWith(github.ref, 'refs/tags/')", StringComparison.Ordinal))
        {
            violations.Add("verify validate должен оставаться только для тегов (dry-run workflow_dispatch не ломается)");
        }

        if (Regex.Matches(workflow, @"fetch-depth:\s*0").Count < 2)
        {
            violations.Add("нужны checkout verify и release с fetch-depth: 0 для проверки истории main");
        }

        Assert.True(
            violations.Count == 0,
            "Release validate должен сверять тег с Directory.Build.props, проверять ancestry на main и передавать токен для fetch: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void Release_workflow_ELF_проверки_fail_closed_и_проверяет_zipalign_bundletool()
    {
        const string workflowPath = ".github/workflows/release.yml";
        var workflow = ReadRequiredDocument(workflowPath);
        var violations = new List<string>();

        foreach (var (stepName, label) in new[]
                 {
                     ("Verify APK metadata and signing certificate", "APK"),
                     ("Publish signed store AAB", "AAB"),
                 })
        {
            var block = FindStepBlock(workflow, stepName);
            if (block is null)
            {
                violations.Add($"нет шага «{stepName}»");
                continue;
            }

            foreach (var marker in new[]
                     {
                         "readelf",
                         "apt-get install -y binutils",
                         "ELF_COUNT",
                         "if [ \"$ELF_COUNT\" -eq 0 ]",
                         "Failed to extract native libraries",
                         "exit 1",
                     })
            {
                if (!block.Contains(marker, StringComparison.Ordinal))
                {
                    violations.Add($"{label}: нет «{marker}»");
                }
            }

            if (Regex.IsMatch(block, @"unzip[^\n]*\|\|\s*true", RegexOptions.CultureInvariant))
            {
                violations.Add($"{label}: unzip не должен игнорировать ошибку через || true");
            }

            if (Regex.IsMatch(block, @"(?i)skipping\s+(?:APK|AAB)\s+ELF", RegexOptions.CultureInvariant))
            {
                violations.Add($"{label}: ELF-проверка не должна быть fail-open (skipping)");
            }
        }

        var apkBlock = FindStepBlock(workflow, "Verify APK metadata and signing certificate");
        if (apkBlock is not null)
        {
            foreach (var marker in new[] { "zipalign", "-c -P 16 -v 4" })
            {
                if (!apkBlock.Contains(marker, StringComparison.Ordinal))
                {
                    violations.Add($"APK: нет «{marker}»");
                }
            }
        }

        var aabBlock = FindStepBlock(workflow, "Publish signed store AAB");
        if (aabBlock is not null)
        {
            foreach (var marker in new[]
                     {
                         "bundletool-all-$BUNDLETOOL_VERSION.jar",
                         "BUNDLETOOL_SHA256",
                         "sha256sum -c -",
                         "validate --bundle=\"$AAB\"",
                         "dump manifest --bundle=\"$AAB\"",
                     })
            {
                if (!aabBlock.Contains(marker, StringComparison.Ordinal))
                {
                    violations.Add($"AAB: нет «{marker}»");
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            "Release workflow должен проверять zipalign/bundletool и 16 KB ELF fail-closed: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void Release_workflow_формирует_заметки_из_CHANGELOG_и_пинит_ReportGenerator()
    {
        const string workflowPath = ".github/workflows/release.yml";
        var workflow = ReadRequiredDocument(workflowPath);
        var ci = ReadRequiredDocument(".github/workflows/ci.yml");
        var releaseBlock = FindRange(workflow, "name: Create GitHub Release", "name: Remove temporary signing keystore");
        Assert.NotNull(releaseBlock);
        var violations = new List<string>();

        if (releaseBlock is not null)
        {
            foreach (var marker in new[]
                     {
                         "CHANGELOG.md",
                         "awk -v version=\"$VERSION\"",
                         "--notes-file",
                         "--generate-notes",
                         "gh release view",
                         "--clobber",
                     })
            {
                if (!releaseBlock.Contains(marker, StringComparison.Ordinal))
                {
                    violations.Add($"release notes/idempotency: нет «{marker}»");
                }
            }
        }

        foreach (var (path, text) in new[] { ("ci.yml", ci), ("release.yml", workflow) })
        {
            if (!text.Contains("dotnet-reportgenerator-globaltool --version 5.6.4", StringComparison.Ordinal))
            {
                violations.Add($"{path}: ReportGenerator не запинен на 5.6.4");
            }
        }

        Assert.True(
            violations.Count == 0,
            "Release notes должны браться из CHANGELOG, а ReportGenerator — быть запинен: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    private static IReadOnlyList<string> GetTestProjectNames()
    {
        var root = ArchitectureTestSupport.FindRepositoryRoot();
        return ArchitectureTestSupport.FindProjectFiles()
            .Where(path => Path.GetRelativePath(root, path)
                .Replace('\\', '/')
                .StartsWith("tests/", StringComparison.Ordinal))
            .Select(ArchitectureTestSupport.GetProjectName)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();
    }

    private static string? FindTestStepBlock(string workflow, string projectName)
    {
        var normalized = workflow.Replace("\r\n", "\n", StringComparison.Ordinal);
        var projectPath = $"tests/{projectName}/{projectName}.csproj";
        var projectIndex = normalized.IndexOf(projectPath, StringComparison.Ordinal);
        if (projectIndex < 0)
        {
            return null;
        }

        var stepStart = normalized[..projectIndex].LastIndexOf("- name:", StringComparison.Ordinal);
        if (stepStart < 0)
        {
            return null;
        }

        var stepEnd = normalized.IndexOf("\n      - name:", projectIndex, StringComparison.Ordinal);
        return stepEnd < 0 ? normalized[stepStart..] : normalized[stepStart..stepEnd];
    }

    private static bool HasSingleSignedArtifactGuard(string block, string signedGlobSuffix)
    {
        if (!block.Contains(signedGlobSuffix, StringComparison.Ordinal))
        {
            return false;
        }

        var hasCount =
            Regex.IsMatch(
                block,
                @"\bwc\s+-l\b|\bmapfile\b|\breadarray\b|\bcompgen\s+-G\b|\bset\s+--\b|\bgrep\s+-c\b",
                RegexOptions.CultureInvariant)
            || block.Contains("${#", StringComparison.Ordinal)
            || block.Contains("$#", StringComparison.Ordinal);
        var comparesToOne = Regex.IsMatch(block, @"(?:-ne|-eq|!=|==|-gt|-lt)\s+""?1\b", RegexOptions.CultureInvariant);
        return hasCount && comparesToOne;
    }

    private static bool ChecksApkMetadata(string block) =>
        block.Contains("package", StringComparison.Ordinal)
        && block.Contains("versionCode", StringComparison.Ordinal)
        && block.Contains("versionName", StringComparison.Ordinal)
        && (block.Contains("$APP_ID", StringComparison.Ordinal)
            || block.Contains("ApplicationId", StringComparison.Ordinal))
        && block.Contains("$VERSION_CODE", StringComparison.Ordinal)
        && Regex.IsMatch(block, @"\$VERSION(?![A-Z0-9_])", RegexOptions.CultureInvariant);

    private static bool ChecksAabMetadata(string block) =>
        block.Contains("versionCode", StringComparison.Ordinal)
        && block.Contains("versionName", StringComparison.Ordinal)
        && (block.Contains("package", StringComparison.OrdinalIgnoreCase)
            || block.Contains("ApplicationId", StringComparison.Ordinal)
            || block.Contains("APP_ID", StringComparison.Ordinal))
        && block.Contains("$VERSION_CODE", StringComparison.Ordinal)
        && Regex.IsMatch(block, @"\$VERSION(?![A-Z0-9_])", RegexOptions.CultureInvariant);

    private static string ReadRequiredDocument(string relativePath)
    {
        var fullPath = ArchitectureTestSupport.GetPathFromRoot(relativePath);
        Assert.True(File.Exists(fullPath), $"Файл не найден: {relativePath}.");
        return File.ReadAllText(fullPath);
    }

    private static string? ExtractRunScript(string stepBlock)
    {
        var normalized = stepBlock.Replace("\r\n", "\n", StringComparison.Ordinal);
        var runMarker = normalized.IndexOf("run: |", StringComparison.Ordinal);
        if (runMarker < 0)
        {
            var inlineRun = Regex.Match(
                normalized,
                @"^\s*run:\s*(?<script>[^\n]+)$",
                RegexOptions.Multiline);
            return inlineRun.Success ? inlineRun.Groups["script"].Value : null;
        }

        var lineEnd = normalized.IndexOf('\n', runMarker);
        return lineEnd < 0 ? string.Empty : normalized[(lineEnd + 1)..];
    }

    private static string RemoveCommentLines(string script) =>
        string.Join(
            "\n",
            script
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Split('\n')
                .Where(line => !line.TrimStart().StartsWith('#')));

    private static bool TryFindDigestExtraction(string script, out string digestVariable)
    {
        digestVariable = string.Empty;
        foreach (var rawLine in script.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var assignment = Regex.Match(
                line,
                @"^(?:local\s+|export\s+)?(?<name>[A-Za-z_][A-Za-z0-9_]*)\s*=\s*(?<rhs>.+)$",
                RegexOptions.CultureInvariant);
            if (!assignment.Success)
            {
                continue;
            }

            var name = assignment.Groups["name"].Value;
            if (name.StartsWith("EXPECTED", StringComparison.OrdinalIgnoreCase)
                || !Regex.IsMatch(
                    name,
                    @"(SHA|FINGERPRINT|DIGEST|CERT)",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                continue;
            }

            var rhs = assignment.Groups["rhs"].Value;
            if (!rhs.Contains("$(", StringComparison.Ordinal) && !rhs.Contains('`'))
            {
                continue;
            }

            if (!Regex.IsMatch(rhs, @"(?i)SHA-?\??256", RegexOptions.CultureInvariant))
            {
                continue;
            }

            var usesCertificateSource =
                rhs.Contains("CERT_INFO", StringComparison.Ordinal)
                || Regex.IsMatch(
                    rhs,
                    @"\b(?:apksigner|jarsigner|keytool|print-certs|printcert)\b",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!usesCertificateSource
                || !Regex.IsMatch(rhs, @"\b(?:sed|grep|awk|cut)\b", RegexOptions.CultureInvariant))
            {
                continue;
            }

            digestVariable = name;
            return true;
        }

        return false;
    }

    private static bool TryFindExpectedComparison(
        string script,
        string digestVariable,
        out string expectedVariable,
        out int comparisonIndex)
    {
        expectedVariable = string.Empty;
        comparisonIndex = -1;
        var escapedDigest = Regex.Escape(digestVariable);
        var pattern =
            @"\[\s*\[?\s*[""']?\$\{?" + escapedDigest +
            @"\}?[""']?\s*(?:!=|-ne)\s*[""']?\$\{?(?<expected>EXPECTED_[A-Z0-9_]*)\}?";
        var match = Regex.Match(script, pattern, RegexOptions.CultureInvariant);
        if (!match.Success)
        {
            var reversePattern =
                @"\[\s*\[?\s*[""']?\$\{?(?<expected>EXPECTED_[A-Z0-9_]*)\}?[""']?\s*(?:!=|-ne)\s*[""']?\$\{?" +
                escapedDigest + @"\}?";
            match = Regex.Match(script, reversePattern, RegexOptions.CultureInvariant);
        }

        if (!match.Success)
        {
            return false;
        }

        expectedVariable = match.Groups["expected"].Value;
        comparisonIndex = match.Index;
        return true;
    }

    /// <summary>Текст шага workflow от строки «- name: {stepName}» до следующего «- name:».</summary>
    private static string? FindStepBlock(string workflow, string stepName) =>
        FindStepBlocks(workflow, stepName).FirstOrDefault();

    private static List<string> FindStepBlocks(string workflow, string stepName)
    {
        var normalized = workflow.Replace("\r\n", "\n", StringComparison.Ordinal);
        var startMarker = $"- name: {stepName}";
        var blocks = new List<string>();
        var searchIndex = 0;
        while (true)
        {
            var start = normalized.IndexOf(startMarker, searchIndex, StringComparison.Ordinal);
            if (start < 0)
            {
                break;
            }

            var next = normalized.IndexOf("\n      - name:", start + startMarker.Length, StringComparison.Ordinal);
            var end = next < 0 ? normalized.Length : next;
            blocks.Add(normalized[start..end]);
            searchIndex = end;
        }

        return blocks;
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
