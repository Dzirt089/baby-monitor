using System.Text.RegularExpressions;

namespace BabyMonitor.Architecture.Tests;

/// <summary>
/// Guard-тесты зоны D аудита v0.7.3 для PairingActivity/DiagnosticsActivity: остановка
/// активной monitoring-сессии при «Забыть устройство», пустая Parent-карточка, поворот экрана,
/// логирование UI-catch, caching списка диагностики и отсутствие синхронного I/O/QR в UI-потоке.
/// </summary>
public sealed class PairingUiAuditTests
{
    private static readonly Regex OffloadMarkerPattern = new(
        @"Task\.Run|Task\.Factory\.StartNew|ThreadPool\.QueueUserWorkItem",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    [Fact]
    public void ForgiveAsync_после_успешного_ForgetAsync_останавливает_активную_мониторинг_сессию()
    {
        var pairing = AuditSourceText.Read("src/BabyMonitor.App/PairingActivity.cs");
        var trustedModel = AuditSourceText.Read("src/BabyMonitor.Application/Pairing/TrustedDevicesScreenModel.cs");
        var forgiveBody = AuditSourceText.TryExtractMethod(pairing, "private async Task ForgiveAsync(");
        Assert.True(forgiveBody is not null, "PairingActivity: не найден метод ForgiveAsync().");
        var trustedForgetBody = AuditSourceText.TryExtractMethod(trustedModel, "public async Task ForgetAsync(");
        Assert.True(
            trustedForgetBody is not null,
            "TrustedDevicesScreenModel: не найден метод ForgetAsync().");

        const string stopPattern =
            @"\b(?:\w*Stop\w*|IForegroundSessionHost|AndroidForegroundSessionHost|_sessionHost|_monitoringHost|_foregroundHost)\b";

        var forgetIndex = forgiveBody!.IndexOf("ForgetAsync(", StringComparison.Ordinal);
        Assert.True(forgetIndex >= 0, "PairingActivity.ForgiveAsync: не найден вызов TrustedModel.ForgetAsync.");

        var afterForget = forgiveBody[(forgetIndex + "ForgetAsync(".Length)..];
        var stopMatch = Regex.Match(afterForget, stopPattern, RegexOptions.CultureInvariant);
        var successMatch = Regex.Match(
            afterForget,
            @"ErrorCode\s+is\s+null|\.IsSuccess\b|Succeeded\b",
            RegexOptions.CultureInvariant);
        var pairingStopsAfterSuccess = stopMatch.Success
            && (!successMatch.Success || stopMatch.Index > successMatch.Index);
        var trustedStops = Regex.IsMatch(trustedForgetBody!, stopPattern, RegexOptions.CultureInvariant);

        Assert.True(
            pairingStopsAfterSuccess || trustedStops,
            "После успешного ForgetAsync («Забыть устройство») должна останавливаться активная " +
            "monitoring-сессия/сервис (StopAsync/ActionStop/StopService).");
    }

    [Fact]
    public void Пустая_Parent_карточка_скрывается_когда_showParentResponse_false()
    {
        var pairing = AuditSourceText.Read("src/BabyMonitor.App/PairingActivity.cs");
        var render = AuditSourceText.TryExtractMethod(pairing, "private void Render()");
        Assert.True(render is not null, "PairingActivity: не найден метод Render().");

        var showParentMatch = Regex.Match(
            render!,
            @"var\s+showParentResponse\s*=\s*(?<expr>.*?);",
            RegexOptions.Singleline | RegexOptions.CultureInvariant);
        Assert.True(
            showParentMatch.Success,
            "PairingActivity.Render: не найдено вычисление showParentResponse.");

        var violations = new List<string>();
        var showParentExpression = showParentMatch.Groups["expr"].Value;
        if (!Regex.IsMatch(
                showParentExpression,
                @"\b_role\s+is\s+DeviceRole\.Parent\b",
                RegexOptions.CultureInvariant))
        {
            violations.Add("showParentResponse: нет проверки _role is DeviceRole.Parent");
        }

        if (!Regex.IsMatch(
                showParentExpression,
                @"\bstate\s+is\s+PairingFlowState\.AwaitingUserConfirmation\b",
                RegexOptions.CultureInvariant))
        {
            violations.Add("showParentResponse: нет проверки state is PairingFlowState.AwaitingUserConfirmation");
        }

        if (!Regex.IsMatch(
                showParentExpression,
                @"_parentModel\s*\?\s*\.\s*ResponseQrPayload\s+is\s+not\s+null",
                RegexOptions.CultureInvariant))
        {
            violations.Add("showParentResponse: пустой _parentModel?.ResponseQrPayload должен скрывать карточку");
        }

        foreach (var view in new[] { "_parentSection", "_responseNote", "_responseQrImage" })
        {
            var visibilityAssignments = Regex.Matches(
                render!,
                $@"\b{view}!?\s*\.\s*Visibility\s*=\s*(?<expr>[^;]+);",
                RegexOptions.Singleline | RegexOptions.CultureInvariant);
            if (visibilityAssignments.Count == 0)
            {
                violations.Add($"{view}.Visibility: не найдено присваивание в Render()");
                continue;
            }

            foreach (Match assignment in visibilityAssignments)
            {
                var expression = assignment.Groups["expr"].Value;
                if (!Regex.IsMatch(
                        expression,
                        @"^\s*showParentResponse\s*\?\s*ViewStates\.Visible\s*:\s*ViewStates\.Gone\s*$",
                        RegexOptions.Singleline | RegexOptions.CultureInvariant))
                {
                    violations.Add(
                        $"{view}.Visibility = {expression.Trim()}: ожидался выбор " +
                        "showParentResponse ? Visible : Gone в обеих ветках");
                }
            }
        }

        var responsePayload = Regex.Match(
            render!,
            @"UpdateQrImage\s*\(\s*_responseQrImage!?\s*,\s*_responseQrSlot\s*,\s*(?<expr>[^;]+?)\)\s*;",
            RegexOptions.Singleline | RegexOptions.CultureInvariant);
        if (!responsePayload.Success
            || !Regex.IsMatch(
                responsePayload.Groups["expr"].Value,
                @"showParentResponse\s*\?\s*_parentModel!?\.ResponseQrPayload\s*:\s*null",
                RegexOptions.CultureInvariant))
        {
            violations.Add(
                "UpdateQrImage(_responseQrImage, _responseQrSlot, ...): payload должен выбираться " +
                "showParentResponse ? _parentModel.ResponseQrPayload : null в обеих ветках");
        }

        Assert.True(
            violations.Count == 0,
            "Parent-карточка и её дочерние view должны скрываться при пустом ResponseQrPayload " +
            "через showParentResponse в обеих ветках: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void PairingActivity_не_пересоздаётся_с_потерей_flow_при_повороте_экрана()
    {
        var pairing = AuditSourceText.Read("src/BabyMonitor.App/PairingActivity.cs");
        var activityAttribute = Regex.Match(
            pairing,
            @"\[Activity\((?<args>.*?)\)\]",
            RegexOptions.CultureInvariant | RegexOptions.Singleline);
        Assert.True(
            activityAttribute.Success,
            "PairingActivity: не найден атрибут [Activity(...)].");

        var args = activityAttribute.Groups["args"].Value;
        var handlesConfigurationChanges = Regex.IsMatch(args, @"\bConfigurationChanges\s*=", RegexOptions.CultureInvariant)
            && Regex.IsMatch(args, @"\bOrientation\b", RegexOptions.CultureInvariant)
            && Regex.IsMatch(args, @"\bScreenSize\b", RegexOptions.CultureInvariant);

        var hasRetainedModel = Regex.IsMatch(
            pairing,
            @"\b(?:OnRetainNonConfigurationInstance|LastNonConfigurationInstance|SetRetainInstance|RetainInstance|ViewModelProvider|ViewModel)\b|\bclass\s+\w*Retained\w*\b",
            RegexOptions.CultureInvariant);

        Assert.True(
            handlesConfigurationChanges || hasRetainedModel,
            "PairingActivity должна сохранять flow/сессию при повороте: ожидался " +
            "ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize или retained-модель.");
    }

    [Fact]
    public void PairingActivity_ConfigChanges_не_содержит_UiMode_чтобы_тема_перезагружалась()
    {
        var pairing = AuditSourceText.Read("src/BabyMonitor.App/PairingActivity.cs");
        var activityAttribute = Regex.Match(
            pairing,
            @"\[Activity\((?<args>.*?)\)\]",
            RegexOptions.CultureInvariant | RegexOptions.Singleline);
        Assert.True(
            activityAttribute.Success,
            "PairingActivity: не найден атрибут [Activity(...)].");

        var args = activityAttribute.Groups["args"].Value;
        var configIndex = args.IndexOf("ConfigurationChanges", StringComparison.Ordinal);
        Assert.True(configIndex >= 0, "PairingActivity: не найден ConfigurationChanges в [Activity(...)].");

        var equalsIndex = args.IndexOf('=', configIndex);
        Assert.True(equalsIndex > configIndex, "PairingActivity: не найдено значение ConfigurationChanges.");

        var expression = args[(equalsIndex + 1)..];
        var nextArgument = Regex.Match(
            expression,
            @",\s*[A-Za-z_]\w*\s*=",
            RegexOptions.CultureInvariant);
        if (nextArgument.Success)
        {
            expression = expression[..nextArgument.Index];
        }

        expression = expression.Trim();
        var flags = Regex.Matches(
                expression,
                @"\bConfigChanges\.(?<flag>[A-Za-z_]\w*)\b",
                RegexOptions.CultureInvariant)
            .Cast<Match>()
            .Select(match => match.Groups["flag"].Value)
            .ToList();

        var violations = new List<string>();
        if (flags.Contains("UiMode", StringComparer.Ordinal))
        {
            violations.Add("ConfigurationChanges содержит UiMode — тема не перезагрузится при смене дня/ночи");
        }

        foreach (var required in new[] { "Orientation", "ScreenSize", "KeyboardHidden" })
        {
            if (!flags.Contains(required, StringComparer.Ordinal))
            {
                violations.Add($"ConfigurationChanges не содержит ConfigChanges.{required}");
            }
        }

        var unexpected = flags
            .Where(flag => flag is not "Orientation" and not "ScreenSize" and not "KeyboardHidden")
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (unexpected.Count > 0)
        {
            violations.Add(
                "ConfigurationChanges содержит лишние флаги: " +
                ArchitectureTestSupport.FormatList(unexpected));
        }

        Assert.True(
            violations.Count == 0,
            "PairingActivity должна сохранять Orientation|ScreenSize|KeyboardHidden без UiMode: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void UI_catch_в_PairingActivity_и_DiagnosticsActivity_логируют_тип_исключения()
    {
        var catchPattern = new Regex(
            @"\bcatch\s*(?:\(\s*(?<type>[A-Za-z_][A-Za-z0-9_\.<>?]*)(?:\s+(?<name>[A-Za-z_]\w*))?\s*\))?(?:\s*when\s*\((?<filter>[^)]*)\))?\s*\{",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);
        var violations = new List<string>();
        var totalClauses = 0;

        foreach (var relativePath in new[]
                 {
                     "src/BabyMonitor.App/PairingActivity.cs",
                     "src/BabyMonitor.App/DiagnosticsActivity.cs",
                 })
        {
            var source = AuditSourceText.Read(relativePath);
            var matches = catchPattern.Matches(source);
            var catchKeywordCount = Regex.Matches(source, @"\bcatch\b", RegexOptions.CultureInvariant).Count;
            if (catchKeywordCount != matches.Count)
            {
                violations.Add(
                    $"{Path.GetFileName(relativePath)}: найдено catch={catchKeywordCount}, " +
                    $"разобрано блоков={matches.Count} — часть catch не проверена");
            }

            foreach (Match match in matches)
            {
                totalClauses++;
                var line = AuditSourceText.GetLineNumber(source, match.Index);
                var type = match.Groups["type"].Success && match.Groups["type"].Value.Length > 0
                    ? match.Groups["type"].Value
                    : "<без типа>";
                var exceptionName = match.Groups["name"].Value;
                var openBrace = match.Index + match.Length - 1;
                var body = AuditSourceText.TryExtractBracedBlock(source, openBrace);
                if (body is null)
                {
                    violations.Add(
                        $"{Path.GetFileName(relativePath)}:{line}: не удалось разобрать тело catch ({type})");
                    continue;
                }

                if (string.IsNullOrEmpty(exceptionName))
                {
                    violations.Add(
                        $"{Path.GetFileName(relativePath)}:{line}: catch ({type}) без имени переменной исключения");
                    continue;
                }

                var logPattern = new Regex(
                    $@"Log\.(?:Warn|Error|Info|Debug)\s*\([^;]*\b{Regex.Escape(exceptionName)}\.GetType\s*\(\s*\)",
                    RegexOptions.CultureInvariant);
                if (!logPattern.IsMatch(body))
                {
                    violations.Add(
                        $"{Path.GetFileName(relativePath)}:{line}: " +
                        $"catch ({type} {exceptionName}) без логирования типа исключения в теле блока");
                }
            }
        }

        Assert.True(
            totalClauses > 0,
            "UI-catch: не найдено ни одного catch-блока в PairingActivity/DiagnosticsActivity — проверка не должна быть ложнозелёной.");
        Assert.True(
            violations.Count == 0,
            "UI-catch в PairingActivity/DiagnosticsActivity должны логировать тип исключения через Log.Warn/Log.Error в теле блока: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void DiagnosticsActivity_кеширует_список_доверенных_устройств_и_не_пересобирает_его_на_каждый_снимок()
    {
        var source = AuditSourceText.Read("src/BabyMonitor.App/DiagnosticsActivity.cs");
        var renderBody = AuditSourceText.TryExtractMethod(source, "private void Render()");
        var renderTrustedBody = AuditSourceText.TryExtractMethod(source, "private void RenderTrustedDevices(");
        Assert.True(renderBody is not null, "DiagnosticsActivity: не найден Render().");
        Assert.True(renderTrustedBody is not null, "DiagnosticsActivity: не найден RenderTrustedDevices().");

        var fieldNames = Regex.Matches(
                source,
                @"^\s*private\s+(?!const\b)(?:static\s+)?(?:readonly\s+)?[^\r\n;=]*?\b(?<name>_[A-Za-z0-9_]+)\b",
                RegexOptions.Multiline | RegexOptions.CultureInvariant)
            .Cast<Match>()
            .Select(match => match.Groups["name"].Value)
            .Distinct(StringComparer.Ordinal);

        var cacheFields = fieldNames
            .Where(name =>
                Regex.IsMatch(
                    name,
                    "(?:cache|cached|last|rendered|signature|fingerprint|hash|version|key|snapshot)",
                    RegexOptions.IgnoreCase)
                && (name.Contains("Trusted", StringComparison.OrdinalIgnoreCase)
                    || name.Contains("Device", StringComparison.OrdinalIgnoreCase)))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();

        var hasCacheCheck = Regex.IsMatch(
                renderTrustedBody!,
                @"if\s*\([^)]*(?:ReferenceEquals|SequenceEqual|string\.Equals|!=|==)[^)]*\)",
                RegexOptions.CultureInvariant)
            || Regex.IsMatch(
                renderBody!,
                @"if\s*\([^)]*(?:ReferenceEquals|SequenceEqual|string\.Equals|_rendered|_last|_cached)[^)]*\)",
                RegexOptions.CultureInvariant);

        Assert.True(
            cacheFields.Count > 0 && hasCacheCheck,
            "DiagnosticsActivity должна кешировать/сравнивать список доверенных устройств и не пересобирать " +
            $"его на каждый snapshot; cacheFields={ArchitectureTestSupport.FormatList(cacheFields)}, hasCacheCheck={hasCacheCheck}.");
    }

    [Fact]
    public void Генерация_QR_не_выполняется_синхронно_в_UI_потоке()
    {
        var pairing = AuditSourceText.Read("src/BabyMonitor.App/PairingActivity.cs");
        const string call = "QrCodeBitmapRenderer.TryCreate";
        var indices = AuditSourceText.FindAllIndices(pairing, call);
        Assert.True(
            indices.Count > 0,
            "PairingActivity: не найден вызов QrCodeBitmapRenderer.TryCreate — " +
            "проверка offload не должна быть ложнозелёной.");

        var synchronous = indices
            .Where(index => !AuditSourceText.IsInsideOffload(pairing, index))
            .Select(index => AuditSourceText.GetLineNumber(pairing, index).ToString(System.Globalization.CultureInfo.InvariantCulture))
            .ToList();

        Assert.True(
            synchronous.Count == 0,
            "Генерация QR (QrCodeBitmapRenderer.TryCreate) должна выполняться вне UI-потока " +
            "(Task.Run/Task.Factory.StartNew): строки " + ArchitectureTestSupport.FormatList(synchronous));
    }

    [Fact]
    public void Чтение_trusted_store_не_выполняется_синхронно_в_UI_потоке()
    {
        var store = AuditSourceText.Read(
            "src/BabyMonitor.Platform.Android/Security/AndroidTrustedDeviceStore.cs");
        var storeMethods = AuditSourceText.ExtractMethods(store);
        var storeOffloaded = new[] { "FindAsync", "GetAllAsync", "SaveAsync", "RemoveAsync" }
            .All(name => AuditSourceText.IsReachableMethodMatching(
                storeMethods,
                name,
                body => OffloadMarkerPattern.IsMatch(body)));

        var pairingModel = AuditSourceText.Read(
            "src/BabyMonitor.Application/Pairing/TrustedDevicesScreenModel.cs");
        var pairingModelMethods = AuditSourceText.ExtractMethods(pairingModel);
        var pairingModelOffloaded = AuditSourceText.IsReachableMethodMatching(
                pairingModelMethods,
                "RefreshAsync",
                body => OffloadMarkerPattern.IsMatch(body))
            && AuditSourceText.IsReachableMethodMatching(
                pairingModelMethods,
                "ForgetAsync",
                body => OffloadMarkerPattern.IsMatch(body));

        var diagnosticsModel = AuditSourceText.Read(
            "src/BabyMonitor.Application/Diagnostics/DiagnosticsScreenModel.cs");
        var diagnosticsModelMethods = AuditSourceText.ExtractMethods(diagnosticsModel);
        var diagnosticsModelOffloaded = AuditSourceText.IsReachableMethodMatching(
            diagnosticsModelMethods,
            "RefreshAsync",
            body => OffloadMarkerPattern.IsMatch(body));

        var pairing = AuditSourceText.Read("src/BabyMonitor.App/PairingActivity.cs");
        var pairingCalls = new[] { "TrustedModel.RefreshAsync", "TrustedModel.ForgetAsync" }
            .SelectMany(token => AuditSourceText.FindAllIndices(pairing, token))
            .ToList();
        var diagnostics = AuditSourceText.Read("src/BabyMonitor.App/DiagnosticsActivity.cs");
        var diagnosticsCalls = AuditSourceText.FindAllIndices(diagnostics, "_model.RefreshAsync");
        var uiCallsOffloaded = pairingCalls.Count > 0
            && diagnosticsCalls.Count > 0
            && pairingCalls.All(index => AuditSourceText.IsInsideOffload(pairing, index))
            && diagnosticsCalls.All(index => AuditSourceText.IsInsideOffload(diagnostics, index));

        Assert.True(
            storeOffloaded || (pairingModelOffloaded && diagnosticsModelOffloaded) || uiCallsOffloaded,
            "Синхронное чтение trusted store (SharedPreferences/JSON) не должно выполняться в UI-потоке: " +
            "нужен Task.Run/StartNew в store/моделях или вокруг вызовов в PairingActivity/DiagnosticsActivity.");
    }

    [Fact]
    public void AndroidTrustedDeviceStore_использует_общий_static_lock_между_экземплярами()
    {
        var store = AuditSourceText.Read(
            "src/BabyMonitor.Platform.Android/Security/AndroidTrustedDeviceStore.cs");
        var lockGates = Regex.Matches(
                store,
                @"\block\s*\(\s*(?<gate>[A-Za-z_]\w*)\s*\)",
                RegexOptions.CultureInvariant)
            .Cast<Match>()
            .Select(match => match.Groups["gate"].Value)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var violations = new List<string>();
        if (lockGates.Count == 0)
        {
            violations.Add("не найден lock(...) для синхронизации общего SharedPreferences");
        }

        foreach (var gate in lockGates)
        {
            var declaration = Regex.Match(
                store,
                $@"^[ \t]*(?:private|internal|public|protected)[ \t]+(?:static[ \t]+)?(?:readonly[ \t]+)?(?:object|SemaphoreSlim)[ \t]+{Regex.Escape(gate)}\b[^;]*;",
                RegexOptions.Multiline | RegexOptions.CultureInvariant);
            if (!declaration.Success)
            {
                violations.Add($"lock ({gate}): не найдено поле-затвор object/SemaphoreSlim");
                continue;
            }

            if (!Regex.IsMatch(declaration.Value, @"\bstatic\b", RegexOptions.CultureInvariant))
            {
                violations.Add(
                    $"lock ({gate}): затвор не static — разные экземпляры AndroidTrustedDeviceStore " +
                    "с одним SharedPreferences не синхронизированы");
            }
        }

        var instanceSync = Regex.Match(
            store,
            @"^[ \t]*private[ \t]+readonly[ \t]+object[ \t]+_sync[ \t]*=",
            RegexOptions.Multiline | RegexOptions.CultureInvariant);
        if (instanceSync.Success)
        {
            violations.Add("_sync объявлен instance readonly object вместо общего static lock");
        }

        Assert.True(
            violations.Count == 0,
            "AndroidTrustedDeviceStore хранит один SharedPreferences для всех экземпляров и должен " +
            "сериализовать доступ общим static lock: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void PairingActivity_не_содержит_мёртвого_поля_или_присваивания_RenderTask()
    {
        var pairing = AuditSourceText.Read("src/BabyMonitor.App/PairingActivity.cs");
        var occurrences = Regex.Matches(
            pairing,
            @"\b_?RenderTask\b",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        var lines = occurrences
            .Cast<Match>()
            .Select(match => AuditSourceText.GetLineNumber(pairing, match.Index))
            .Distinct()
            .OrderBy(line => line)
            .Select(line => line.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .ToList();

        Assert.True(
            occurrences.Count == 0,
            "В PairingActivity не должно быть мёртвого поля/присваивания RenderTask/_renderTask " +
            "(case-insensitive); найдено в строках: " +
            ArchitectureTestSupport.FormatList(lines) + ".");
    }

    [Fact]
    public void PublishQrFailure_сбрасывает_RequestedPayload_и_обновляет_только_ошибку_без_полного_Render()
    {
        var pairing = AuditSourceText.Read("src/BabyMonitor.App/PairingActivity.cs");
        var failureBody = AuditSourceText.TryExtractMethod(pairing, "private void PublishQrFailure(")
            ?? AuditSourceText.ExtractMethods(pairing)
                .Values
                .FirstOrDefault(method =>
                    Regex.IsMatch(method, @"\bQrRenderFailedErrorCode\b", RegexOptions.CultureInvariant)
                    && Regex.IsMatch(method, @"\bSetLocalError\s*\(", RegexOptions.CultureInvariant));
        var updateBody = AuditSourceText.TryExtractMethod(pairing, "private void UpdateQrImage(");
        var violations = new List<string>();

        if (failureBody is null)
        {
            violations.Add("PublishQrFailure не найден — негде проверить сброс RequestedPayload и отсутствие Render()");
        }
        else
        {
            var resets = Regex.Matches(
                failureBody,
                @"\bRequestedPayload\s*=\s*null\s*;",
                RegexOptions.CultureInvariant);
            if (resets.Count == 0)
            {
                violations.Add(
                    "PublishQrFailure: нет slot.RequestedPayload = null — после ошибки QR " +
                    "payload остаётся прежним и следующий Render() не запускает повторный рендер");
            }
            else
            {
                var resetIndex = resets[0].Index;
                var guardReturnIndex = failureBody.IndexOf("return;", StringComparison.Ordinal);
                if (guardReturnIndex >= 0 && resetIndex <= guardReturnIndex)
                {
                    violations.Add(
                        "PublishQrFailure: RequestedPayload сбрасывается до выхода устаревшего рендера — " +
                        "поздний callback ошибки может сбросить актуальный payload");
                }
            }

            var fullRender = Regex.Match(
                failureBody,
                @"(?<![\w.])Render\s*\(\s*\)\s*;",
                RegexOptions.CultureInvariant);
            if (fullRender.Success)
            {
                violations.Add(
                    "PublishQrFailure: вызов полного Render() в ветке ошибки запускает " +
                    "RenderQrAsync→PublishQrFailure заново (петля failure→Render→RenderQrAsync→failure); " +
                    "нужно обновлять только ошибку через RenderError()");
            }

            var updatesOnlyError = Regex.IsMatch(
                failureBody,
                @"\b(?:RenderError|UpdateError|ShowError)\w*\s*\(|_error!?\.(?:Visibility|Text)\b",
                RegexOptions.CultureInvariant);
            if (!updatesOnlyError)
            {
                violations.Add(
                    "PublishQrFailure: после SetLocalError не обновляется только ошибка " +
                    "(ожидался RenderError() или эквивалент без полного Render())");
            }
        }

        if (updateBody is null)
        {
            violations.Add("UpdateQrImage не найден — негде проверить ранний выход по RequestedPayload");
        }
        else
        {
            var earlyReturnByPayload = AuditSourceText.ExtractIfStatements(updateBody)
                .Any(statement =>
                    Regex.IsMatch(statement.Condition, @"\bRequestedPayload\b", RegexOptions.CultureInvariant)
                    && Regex.IsMatch(statement.Body, @"\breturn\s*;", RegexOptions.CultureInvariant));
            if (!earlyReturnByPayload)
            {
                violations.Add(
                    "UpdateQrImage: ранний выход должен сравнивать RequestedPayload с payload, " +
                    "чтобы сброс в ошибке запускал повторный рендер");
            }
        }

        Assert.True(
            violations.Count == 0,
            "При ошибке рендера QR PublishQrFailure должен сбросить RequestedPayload и обновить " +
            "только ошибку (RenderError/эквивалент), не вызывая полный Render(), иначе возникает " +
            "петля failure→Render→RenderQrAsync→failure: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void PublishQrBitmap_после_ошибки_QR_очищает_локальную_ошибку_и_обновляет_экран_без_полного_Render()
    {
        var pairing = AuditSourceText.Read("src/BabyMonitor.App/PairingActivity.cs");
        var publishBody = AuditSourceText.TryExtractMethod(pairing, "private void PublishQrBitmap(");
        Assert.True(publishBody is not null, "PairingActivity: не найден метод PublishQrBitmap().");

        var body = publishBody!;
        var violations = new List<string>();
        var bitmapAssignment = body.IndexOf("slot.Bitmap = bitmap;", StringComparison.Ordinal);
        if (bitmapAssignment < 0
            || !body.Contains("SetImageBitmap(bitmap)", StringComparison.Ordinal))
        {
            violations.Add("PublishQrBitmap: успешный путь не публикует bitmap в slot/imageView");
        }

        var clearStatements = AuditSourceText.ExtractIfStatements(body)
            .Where(statement =>
                Regex.IsMatch(statement.Body, @"\bClearLocalError\s*\(\s*\)", RegexOptions.CultureInvariant))
            .ToList();
        var clearsQrFailureError = clearStatements.Any(statement =>
            Regex.IsMatch(statement.Condition, @"\b_localErrorCode\b", RegexOptions.CultureInvariant)
            && Regex.IsMatch(statement.Condition, @"\bQrRenderFailedErrorCode\b", RegexOptions.CultureInvariant));
        if (!clearsQrFailureError)
        {
            violations.Add(
                "PublishQrBitmap: при успешной публикации после ошибки pairing.qr_render_failed " +
                "локальная ошибка не очищается под условием совпадения _localErrorCode с " +
                "QrRenderFailedErrorCode через ClearLocalError()");
        }
        else
        {
            var clearStatement = clearStatements.First(statement =>
                Regex.IsMatch(statement.Condition, @"\b_localErrorCode\b", RegexOptions.CultureInvariant)
                && Regex.IsMatch(statement.Condition, @"\bQrRenderFailedErrorCode\b", RegexOptions.CultureInvariant));
            var guardReturnIndex = body.IndexOf("return;", StringComparison.Ordinal);
            if ((guardReturnIndex >= 0 && clearStatement.Index < guardReturnIndex)
                || (bitmapAssignment >= 0 && clearStatement.Index < bitmapAssignment))
            {
                violations.Add(
                    "PublishQrBitmap: ClearLocalError() вызывается до guard устаревшего рендера или до " +
                    "публикации bitmap — поздний/неуспешный рендер может очистить актуальную ошибку");
            }
        }

        var updatesErrorOnScreen = Regex.IsMatch(
            body,
            @"\b(?:RenderError|UpdateError|ShowError)\w*\s*\(|_error!?\.(?:Visibility|Text)\b",
            RegexOptions.CultureInvariant);
        if (!updatesErrorOnScreen)
        {
            violations.Add(
                "PublishQrBitmap: экран ошибки не обновляется через RenderError()/эквивалент после " +
                "очистки локальной ошибки");
        }

        if (Regex.IsMatch(
                body,
                @"(?<![\w.])Render\s*\(\s*\)\s*;",
                RegexOptions.CultureInvariant))
        {
            violations.Add(
                "PublishQrBitmap: успешная ветка не должна вызывать полный Render() — обновление " +
                "ошибки должно идти через RenderError()/эквивалент без полного Render-цикла");
        }

        Assert.True(
            violations.Count == 0,
            "PublishQrBitmap после успешного рендера поверх ошибки pairing.qr_render_failed должен " +
            "очищать локальную ошибку по совпадению кода и обновлять экран без полного Render-цикла: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void PairingActivity_QR_сохраняет_отмену_утилизацию_и_защиту_от_гонок()
    {
        var pairing = AuditSourceText.Read("src/BabyMonitor.App/PairingActivity.cs");
        var violations = new List<string>();

        var updateBody = AuditSourceText.TryExtractMethod(pairing, "private void UpdateQrImage(");
        var renderQrBody = AuditSourceText.TryExtractMethod(pairing, "private async Task RenderQrAsync(");
        var publishBitmapBody = AuditSourceText.TryExtractMethod(pairing, "private void PublishQrBitmap(");
        var publishFailureBody = AuditSourceText.TryExtractMethod(pairing, "private void PublishQrFailure(");
        var disposeSlotBody = AuditSourceText.TryExtractMethod(pairing, "private void DisposeQrSlot(");
        var cancelRenderBody = AuditSourceText.TryExtractMethod(pairing, "private static void CancelQrRender(");
        var destroyBody = AuditSourceText.TryExtractMethod(pairing, "protected override void OnDestroy()");

        if (updateBody is null)
        {
            violations.Add("не найден UpdateQrImage");
        }
        else
        {
            if (!Regex.IsMatch(updateBody, @"\bslot\.RenderVersion\s*(?:\+\+|\+=\s*1)", RegexOptions.CultureInvariant))
            {
                violations.Add("UpdateQrImage: RenderVersion не увеличивается — поздний рендер не отсекается");
            }

            if (!Regex.IsMatch(updateBody, @"\bCreateLinkedTokenSource\s*\(\s*_lifetime\.Token\s*\)", RegexOptions.CultureInvariant))
            {
                violations.Add("UpdateQrImage: CTS рендера не связан с _lifetime.Token");
            }

            if (!Regex.IsMatch(updateBody, @"\bCancelQrRender\s*\(", RegexOptions.CultureInvariant)
                || !Regex.IsMatch(updateBody, @"\bRecycleQrBitmap\s*\(\s*slot\.Bitmap\s*\)", RegexOptions.CultureInvariant))
            {
                violations.Add("UpdateQrImage: не отменяет прошлый рендер или не освобождает прошлый bitmap");
            }

            if (!Regex.IsMatch(updateBody, @"\bslot\.RenderCancellation\s*=\s*cancellation\s*;", RegexOptions.CultureInvariant)
                || !Regex.IsMatch(updateBody, @"\bRenderQrAsync\s*\(", RegexOptions.CultureInvariant))
            {
                violations.Add("UpdateQrImage: не сохраняет активный CTS или не запускает RenderQrAsync");
            }

            if (!Regex.IsMatch(
                    updateBody,
                    @"\bObserveQrRender\s*\(\s*RenderQrAsync\s*\(",
                    RegexOptions.CultureInvariant))
            {
                violations.Add(
                    "UpdateQrImage: задача RenderQrAsync должна наблюдаться через " +
                    "ObserveQrRender(RenderQrAsync(...)), иначе ошибки рендера теряются");
            }

            if (!Regex.IsMatch(updateBody, @"\bslot\.RequestedPayload\s*=\s*payload\s*;", RegexOptions.CultureInvariant))
            {
                violations.Add("UpdateQrImage: не запоминает RequestedPayload");
            }
        }

        if (renderQrBody is null)
        {
            violations.Add("не найден RenderQrAsync");
        }
        else
        {
            if (!Regex.IsMatch(renderQrBody, @"\bTask\.Run\s*\(", RegexOptions.CultureInvariant)
                || !Regex.IsMatch(renderQrBody, @"\bQrCodeBitmapRenderer\.TryCreate\s*\(", RegexOptions.CultureInvariant))
            {
                violations.Add("RenderQrAsync: генерация QR не вынесена в Task.Run");
            }

            if (!Regex.IsMatch(renderQrBody, @"\btoken\.IsCancellationRequested\b", RegexOptions.CultureInvariant)
                || !Regex.IsMatch(renderQrBody, @"\b_destroyed\b", RegexOptions.CultureInvariant)
                || !Regex.IsMatch(renderQrBody, @"\bRecycleQrBitmap\s*\(\s*bitmap\s*\)", RegexOptions.CultureInvariant))
            {
                violations.Add("RenderQrAsync: нет проверки отмены/_destroyed и освобождения bitmap");
            }

            if (!Regex.IsMatch(renderQrBody, @"\bcatch\s*\(\s*OperationCanceledException\b", RegexOptions.CultureInvariant)
                || !Regex.IsMatch(renderQrBody, @"Log\.Warn\s*\([^;]*\.GetType\s*\(\s*\)", RegexOptions.CultureInvariant))
            {
                violations.Add("RenderQrAsync: отмена не перехватывается или не логируется");
            }

            if (!Regex.IsMatch(renderQrBody, @"\bPublishQrBitmap\s*\(\s*imageView\s*,\s*slot\s*,\s*version\s*,\s*bitmap\s*,\s*cancellation\s*\)", RegexOptions.CultureInvariant)
                || !Regex.IsMatch(renderQrBody, @"\bPublishQrFailure\s*\(\s*slot\s*,\s*version\s*,\s*cancellation\s*\)", RegexOptions.CultureInvariant))
            {
                violations.Add("RenderQrAsync: публикация не передаёт version/cancellation для защиты от гонок");
            }
        }

        var observeRenderBody = AuditSourceText.TryExtractMethod(pairing, "private static void ObserveQrRender(");
        if (observeRenderBody is null)
        {
            violations.Add("не найден ObserveQrRender — задача рендера остаётся без наблюдения");
        }
        else
        {
            if (!Regex.IsMatch(observeRenderBody, @"\bContinueWith\s*\(", RegexOptions.CultureInvariant)
                || !Regex.IsMatch(
                    observeRenderBody,
                    @"Log\.(?:Warn|Error)\s*\([^;]*\.GetType\s*\(\s*\)",
                    RegexOptions.CultureInvariant))
            {
                violations.Add(
                    "ObserveQrRender: ошибки задачи рендера должны наблюдаться и логироваться " +
                    "типом исключения (ContinueWith + Log.Warn)");
            }
        }

        if (publishBitmapBody is null)
        {
            violations.Add("не найден PublishQrBitmap");
        }
        else
        {
            var hasStaleGuard = AuditSourceText.ExtractIfStatements(publishBitmapBody)
                .Any(statement =>
                    Regex.IsMatch(statement.Condition, @"\b_destroyed\b", RegexOptions.CultureInvariant)
                    && Regex.IsMatch(statement.Condition, @"RenderVersion\s*!=\s*version", RegexOptions.CultureInvariant)
                    && Regex.IsMatch(statement.Condition, @"ReferenceEquals\s*\(\s*slot\.RenderCancellation\s*,\s*cancellation\s*\)", RegexOptions.CultureInvariant)
                    && Regex.IsMatch(statement.Condition, @"cancellation\.IsCancellationRequested", RegexOptions.CultureInvariant)
                    && Regex.IsMatch(statement.Body, @"\bRecycleQrBitmap\s*\(\s*bitmap\s*\)", RegexOptions.CultureInvariant)
                    && Regex.IsMatch(statement.Body, @"\breturn\s*;", RegexOptions.CultureInvariant));
            if (!hasStaleGuard)
            {
                violations.Add(
                    "PublishQrBitmap: нет guard _destroyed/RenderVersion/ReferenceEquals/IsCancellationRequested " +
                    "с освобождением устаревшего bitmap");
            }

            if (!Regex.IsMatch(publishBitmapBody, @"\bcancellation\.Dispose\s*\(\s*\)", RegexOptions.CultureInvariant))
            {
                violations.Add("PublishQrBitmap: активный CTS не освобождается");
            }

            if (!Regex.IsMatch(publishBitmapBody, @"\bslot\.RenderCancellation\s*=\s*null\s*;", RegexOptions.CultureInvariant)
                || !Regex.IsMatch(publishBitmapBody, @"\bRecycleQrBitmap\s*\(\s*slot\.Bitmap\s*\)", RegexOptions.CultureInvariant)
                || !Regex.IsMatch(publishBitmapBody, @"\bslot\.Bitmap\s*=\s*bitmap\s*;", RegexOptions.CultureInvariant))
            {
                violations.Add("PublishQrBitmap: не сбрасывает CTS/не заменяет и не освобождает bitmap");
            }
        }

        if (publishFailureBody is null)
        {
            violations.Add("не найден PublishQrFailure");
        }
        else
        {
            var hasFailureGuard = AuditSourceText.ExtractIfStatements(publishFailureBody)
                .Any(statement =>
                    Regex.IsMatch(statement.Condition, @"\b_destroyed\b", RegexOptions.CultureInvariant)
                    && Regex.IsMatch(statement.Condition, @"RenderVersion\s*!=\s*version", RegexOptions.CultureInvariant)
                    && Regex.IsMatch(statement.Condition, @"ReferenceEquals\s*\(\s*slot\.RenderCancellation\s*,\s*cancellation\s*\)", RegexOptions.CultureInvariant)
                    && Regex.IsMatch(statement.Body, @"\breturn\s*;", RegexOptions.CultureInvariant));
            if (!hasFailureGuard)
            {
                violations.Add("PublishQrFailure: нет guard _destroyed/RenderVersion/ReferenceEquals для отсечения позднего callback");
            }

            if (!Regex.IsMatch(publishFailureBody, @"\bcancellation\.Dispose\s*\(\s*\)", RegexOptions.CultureInvariant)
                || !Regex.IsMatch(publishFailureBody, @"\bRecycleQrBitmap\s*\(\s*slot\.Bitmap\s*\)", RegexOptions.CultureInvariant)
                || !Regex.IsMatch(publishFailureBody, @"\bslot\.Bitmap\s*=\s*null\s*;", RegexOptions.CultureInvariant))
            {
                violations.Add("PublishQrFailure: не освобождает CTS/bitmap при ошибке");
            }
        }

        if (disposeSlotBody is null)
        {
            violations.Add("не найден DisposeQrSlot");
        }
        else
        {
            if (!Regex.IsMatch(disposeSlotBody, @"\bslot\.RenderVersion\s*(?:\+\+|\+=\s*1)", RegexOptions.CultureInvariant)
                || !Regex.IsMatch(disposeSlotBody, @"\bCancelQrRender\s*\(", RegexOptions.CultureInvariant)
                || !Regex.IsMatch(disposeSlotBody, @"\bRecycleQrBitmap\s*\(\s*slot\.Bitmap\s*\)", RegexOptions.CultureInvariant))
            {
                violations.Add("DisposeQrSlot: не инвалидирует/отменяет рендер и не освобождает bitmap");
            }

            if (!Regex.IsMatch(disposeSlotBody, @"\bslot\.Bitmap\s*=\s*null\s*;", RegexOptions.CultureInvariant)
                || !Regex.IsMatch(disposeSlotBody, @"\bslot\.RequestedPayload\s*=\s*null\s*;", RegexOptions.CultureInvariant))
            {
                violations.Add("DisposeQrSlot: не очищает Bitmap/RequestedPayload");
            }
        }

        if (cancelRenderBody is null)
        {
            violations.Add("не найден CancelQrRender");
        }
        else
        {
            if (!Regex.IsMatch(cancelRenderBody, @"\bcancellation\.Cancel\s*\(\s*\)", RegexOptions.CultureInvariant)
                || !Regex.IsMatch(cancelRenderBody, @"\bcancellation\.Dispose\s*\(\s*\)", RegexOptions.CultureInvariant))
            {
                violations.Add("CancelQrRender: не отменяет и не освобождает CTS");
            }

            if (!Regex.IsMatch(cancelRenderBody, @"\bcatch\s*\(\s*Exception\b", RegexOptions.CultureInvariant)
                || !Regex.IsMatch(cancelRenderBody, @"Log\.Warn\s*\([^;]*\.GetType\s*\(\s*\)", RegexOptions.CultureInvariant))
            {
                violations.Add("CancelQrRender: ошибка отмены не логируется типом исключения");
            }
        }

        if (destroyBody is null)
        {
            violations.Add("не найден OnDestroy");
        }
        else
        {
            if (!Regex.IsMatch(destroyBody, @"\b_destroyed\s*=\s*true\s*;", RegexOptions.CultureInvariant)
                || !Regex.IsMatch(destroyBody, @"\b_lifetime\.Cancel\s*\(\s*\)", RegexOptions.CultureInvariant)
                || !Regex.IsMatch(destroyBody, @"\b_lifetime\.Dispose\s*\(\s*\)", RegexOptions.CultureInvariant))
            {
                violations.Add("OnDestroy: не выставляет _destroyed и не отменяет/освобождает _lifetime");
            }

            if (!Regex.IsMatch(destroyBody, @"\bDisposeQrSlot\s*\(\s*_qrSlot\s*\)", RegexOptions.CultureInvariant)
                || !Regex.IsMatch(destroyBody, @"\bDisposeQrSlot\s*\(\s*_responseQrSlot\s*\)", RegexOptions.CultureInvariant))
            {
                violations.Add("OnDestroy: не освобождает оба QR-слота");
            }
        }

        Assert.True(
            violations.Count == 0,
            "PairingActivity должен сохранять асинхронную отмену QR, утилизацию ресурсов и защиту от гонок: " +
            ArchitectureTestSupport.FormatList(violations));
    }
}
