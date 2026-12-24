using System.Text;
using System.Text.RegularExpressions;

namespace BabyMonitor.Architecture.Tests;

/// <summary>
/// Guard-тесты зоны D аудита v0.7.3: contentIntent постоянного уведомления, сохранение
/// standalone alarm Parent, DND-bypass перед тревогой/fallback настроек и устаревший
/// media-callback после Stop.
/// </summary>
public sealed class ForegroundNotificationAuditTests
{
    private static readonly Regex ActionConstantPattern = new(
        "public\\s+const\\s+string\\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)\\s*=\\s*\"(?<value>[^\"]+)\"\\s*;",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex SessionGuardPattern = new(
        @"\b(?:_mediaSession|_mediaGeneration|IsCurrentGeneration)\b",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    [Fact]
    public void ContentIntent_постоянного_уведомления_использует_общий_action_и_не_ссылается_на_CLR_класс()
    {
        var service = AuditSourceText.Read(
            "src/BabyMonitor.Platform.Android/ForegroundServices/MonitoringForegroundService.cs");
        var activity = AuditSourceText.Read("src/BabyMonitor.App/MonitoringActivity.cs");
        var intentKeys = AuditSourceText.Read("src/BabyMonitor.Application/Monitoring/MonitoringIntentKeys.cs");

        var actionConstants = ActionConstantPattern.Matches(intentKeys)
            .Cast<Match>()
            .Select(match => new
            {
                Name = match.Groups["name"].Value,
                Value = match.Groups["value"].Value
            })
            .Where(item => !string.Equals(item.Name, "Role", StringComparison.Ordinal)
                && !string.Equals(item.Value, "babymonitor.role", StringComparison.Ordinal))
            .ToList();

        var violations = new List<string>();
        if (actionConstants.Count == 0)
        {
            violations.Add("MonitoringIntentKeys не объявляет общий action для открытия экрана мониторинга");
        }

        if (service.Contains("\"BabyMonitor.App.MonitoringActivity\"", StringComparison.Ordinal))
        {
            violations.Add(
                "MonitoringForegroundService всё ещё ссылается на несуществующий Java-класс BabyMonitor.App.MonitoringActivity");
        }

        if (service.Contains("SetClassName", StringComparison.Ordinal))
        {
            violations.Add("MonitoringForegroundService использует SetClassName вместо общего action");
        }

        var activityAttribute = Regex.Match(activity, @"\[Activity\((?<args>.*?)\)\]", RegexOptions.Singleline);
        if (!activityAttribute.Success)
        {
            violations.Add("MonitoringActivity: не найден атрибут [Activity(...)]");
        }
        else if (!Regex.IsMatch(activityAttribute.Groups["args"].Value, @"\bLaunchMode\s*=\s*[^,\)]*\bSingleTop\b"))
        {
            violations.Add("MonitoringActivity: ожидался LaunchMode = LaunchMode.SingleTop");
        }

        var intentFilter = Regex.Match(activity, @"\[IntentFilter\b(?<args>[^\]]*)\]", RegexOptions.Singleline);
        if (!intentFilter.Success)
        {
            violations.Add("MonitoringActivity: не объявлен [IntentFilter] для общего action");
        }
        else if (actionConstants.Count > 0)
        {
            var hasSharedAction = actionConstants.Any(action =>
            {
                var serviceUsesAction = Regex.IsMatch(
                    service,
                    $@"(?:SetAction|new\s+Intent)\s*\([^;]*MonitoringIntentKeys\.{Regex.Escape(action.Name)}\b",
                    RegexOptions.CultureInvariant);
                var filterArgs = intentFilter.Groups["args"].Value;
                var filterUsesAction = filterArgs.Contains($"MonitoringIntentKeys.{action.Name}", StringComparison.Ordinal)
                    || filterArgs.Contains($"\"{action.Value}\"", StringComparison.Ordinal);
                return serviceUsesAction && filterUsesAction;
            });

            if (!hasSharedAction)
            {
                violations.Add(
                    "общий action не найден одновременно в SetAction/Intent сервиса и в [IntentFilter] MonitoringActivity");
            }
        }

        var populateNotification = AuditSourceText.TryExtractMethod(service, "private Notification PopulateNotification(");
        if (populateNotification is null)
        {
            violations.Add("MonitoringForegroundService: не найден метод PopulateNotification(");
        }
        else
        {
            var intentDeclaration = Regex.Match(
                populateNotification,
                @"var\s+(?<intent>[A-Za-z_]\w*)\s*=\s*new\s+Intent\s*\(\s*(?<action>MonitoringIntentKeys\.[A-Za-z_]\w*)\s*\)\s*;",
                RegexOptions.CultureInvariant);
            if (!intentDeclaration.Success)
            {
                violations.Add("PopulateNotification: не найден new Intent(MonitoringIntentKeys.*) для contentIntent");
            }
            else
            {
                var intentVariable = intentDeclaration.Groups["intent"].Value;
                var actionName = intentDeclaration.Groups["action"].Value["MonitoringIntentKeys.".Length..];
                var action = actionConstants.FirstOrDefault(item =>
                    string.Equals(item.Name, actionName, StringComparison.Ordinal));
                if (action is null)
                {
                    violations.Add(
                        $"PopulateNotification использует неизвестный action MonitoringIntentKeys.{actionName}");
                }
                else if (!Regex.IsMatch(
                             activity,
                             $@"\[IntentFilter\b[^\]]*MonitoringIntentKeys\.{Regex.Escape(action.Name)}\b|\[IntentFilter\b[^\]]*""{Regex.Escape(action.Value)}""",
                             RegexOptions.Singleline | RegexOptions.CultureInvariant))
                {
                    violations.Add(
                        $"MonitoringActivity [IntentFilter] не содержит action MonitoringIntentKeys.{action.Name}");
                }

                var escapedIntent = Regex.Escape(intentVariable);
                if (!Regex.IsMatch(
                        populateNotification,
                        $@"\b{escapedIntent}\s*\.\s*SetPackage\s*\(\s*PackageName\s*\)",
                        RegexOptions.CultureInvariant))
                {
                    violations.Add(
                        $"PopulateNotification: {intentVariable}.SetPackage(PackageName) не связан с contentIntent");
                }

                if (!Regex.IsMatch(
                        populateNotification,
                        $@"\b{escapedIntent}\s*\.\s*PutExtra\s*\(\s*MonitoringIntentKeys\.Role\s*,\s*role\.ToString\s*\(\s*\)\s*\)",
                        RegexOptions.CultureInvariant))
                {
                    violations.Add(
                        $"PopulateNotification: {intentVariable}.PutExtra(MonitoringIntentKeys.Role, role.ToString()) не связан с contentIntent");
                }

                if (!Regex.IsMatch(
                        populateNotification,
                        $@"builder\s*\.\s*SetContentIntent\s*\(\s*PendingIntent\s*\.\s*GetActivity\s*\([^;]*?\b{escapedIntent}\b",
                        RegexOptions.Singleline | RegexOptions.CultureInvariant))
                {
                    violations.Add(
                        "PopulateNotification: SetContentIntent(PendingIntent.GetActivity(...)) не использует тот же intent");
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            "contentIntent постоянного уведомления должен использовать общий action + IntentFilter/SingleTop, " +
            "а не имя CLR-класса: " + ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void DismissParentAlarmOnStop_проверяет_владение_сессией_перед_отменой_alarm_уведомления()
    {
        var service = AuditSourceText.Read(
            "src/BabyMonitor.Platform.Android/ForegroundServices/MonitoringForegroundService.cs");
        var method = AuditSourceText.TryExtractMethod(service, "private void DismissParentAlarmOnStop()");
        Assert.True(method is not null, "MonitoringForegroundService: не найден метод DismissParentAlarmOnStop().");

        var cancelIndex = method!.IndexOf("CancelAlarmNotificationOnly()", StringComparison.Ordinal);
        Assert.True(
            cancelIndex >= 0,
            "DismissParentAlarmOnStop: не найден вызов CancelAlarmNotificationOnly().");

        var ownershipIndex = AuditSourceText.FindEarliestIndex(method, @"\b_snapshot\b", @"\bSnapshot\b");
        Assert.True(
            ownershipIndex >= 0,
            "DismissParentAlarmOnStop должен проверять владение сессией/_snapshot: " +
            "bind-only экземпляр сервиса не должен снимать standalone Parent alarm.");
        Assert.True(
            ownershipIndex < cancelIndex,
            "DismissParentAlarmOnStop должен проверять _snapshot/владение ДО CancelAlarmNotificationOnly().");

        var methodPrefix = method![..cancelIndex];
        var ownedVariables = new HashSet<string>(StringComparer.Ordinal);
        var nullVariables = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match assignment in Regex.Matches(
                     methodPrefix,
                     @"(?<name>[A-Za-z_]\w*)\s*=\s*(?<value>[^;]+);",
                     RegexOptions.Singleline | RegexOptions.CultureInvariant))
        {
            var name = assignment.Groups["name"].Value;
            var value = assignment.Groups["value"].Value;
            if (Regex.IsMatch(
                    value,
                    @"\b_snapshot\s+is\s+not\s+null\b|\b_snapshot\s*!=\s*null\b",
                    RegexOptions.CultureInvariant))
            {
                ownedVariables.Add(name);
            }
            else if (Regex.IsMatch(
                         value,
                         @"\b_snapshot\s+is\s+null\b|\b_snapshot\s*==\s*null\b",
                         RegexOptions.CultureInvariant))
            {
                nullVariables.Add(name);
            }
        }

        static bool MatchesNullCondition(
            string condition,
            IReadOnlySet<string> owned,
            IReadOnlySet<string> nulls)
        {
            if (Regex.IsMatch(
                    condition,
                    @"\b_snapshot\s+is\s+null\b|\b_snapshot\s*==\s*null\b",
                    RegexOptions.CultureInvariant))
            {
                return true;
            }

            if (nulls.Any(name => Regex.IsMatch(
                    condition,
                    $@"(?<![!])\b{Regex.Escape(name)}\b",
                    RegexOptions.CultureInvariant)))
            {
                return true;
            }

            return owned.Any(name => Regex.IsMatch(
                condition,
                $@"!\s*{Regex.Escape(name)}\b|{Regex.Escape(name)}\s*==\s*false\b",
                RegexOptions.CultureInvariant));
        }

        static bool MatchesOwnedCondition(
            string condition,
            IReadOnlySet<string> owned,
            IReadOnlySet<string> nulls)
        {
            if (Regex.IsMatch(
                    condition,
                    @"\b_snapshot\s+is\s+not\s+null\b|\b_snapshot\s*!=\s*null\b",
                    RegexOptions.CultureInvariant))
            {
                return true;
            }

            if (owned.Any(name => Regex.IsMatch(
                    condition,
                    $@"(?<![!])\b{Regex.Escape(name)}\b",
                    RegexOptions.CultureInvariant)))
            {
                return true;
            }

            return nulls.Any(name => Regex.IsMatch(
                condition,
                $@"!\s*{Regex.Escape(name)}\b|{Regex.Escape(name)}\s*==\s*false\b",
                RegexOptions.CultureInvariant));
        }

        var guardedCancel = AuditSourceText.ExtractIfStatements(methodPrefix)
            .Any(statement =>
            {
                var condition = statement.Condition;
                if (Regex.IsMatch(
                        statement.Body,
                        @"\b(?:return|throw|continue|break)\b",
                        RegexOptions.CultureInvariant)
                    && !statement.Body.Contains("CancelAlarmNotificationOnly", StringComparison.Ordinal))
                {
                    return MatchesNullCondition(condition, ownedVariables, nullVariables);
                }

                return statement.Body.Contains("CancelAlarmNotificationOnly", StringComparison.Ordinal)
                    && MatchesOwnedCondition(condition, ownedVariables, nullVariables);
            });

        Assert.True(
            guardedCancel,
            "DismissParentAlarmOnStop: CancelAlarmNotificationOnly() должен быть под условием, " +
            "которое выходит/не отменяет alarm при _snapshot == null (bind-only экземпляр).");
    }

    [Fact]
    public void DND_bypass_переоценивается_перед_показом_тревоги_Parent()
    {
        var service = AuditSourceText.Read(
            "src/BabyMonitor.Platform.Android/ForegroundServices/MonitoringForegroundService.cs");
        var methods = AuditSourceText.ExtractMethods(service);
        Assert.True(
            methods.ContainsKey("ShowParentAlarmNotification"),
            "MonitoringForegroundService: не найден метод ShowParentAlarmNotification().");

        static bool IsDndReevaluation(string body) =>
            (body.Contains("SetBypassDnd", StringComparison.Ordinal)
                && (body.Contains("IsGranted", StringComparison.Ordinal)
                    || body.Contains("_notificationPolicyAccess", StringComparison.Ordinal)))
            || Regex.IsMatch(
                body,
                @"_notificationPolicyAccess\s*\??\.\s*\w*(?:Bypass|Dnd|Granted)\w*\s*\(",
                RegexOptions.CultureInvariant);

        var dndReevaluated = AuditSourceText.IsReachableMethodMatching(
                methods,
                "ShowParentAlarmNotification",
                IsDndReevaluation)
            || AuditSourceText.IsReachableMethodMatching(
                methods,
                "UpdateParentLossAlarm",
                IsDndReevaluation);

        Assert.True(
            dndReevaluated,
            "Перед показом Parent alarm сервис должен переоценить DND-bypass (IsGranted/SetBypassDnd " +
            "в ShowParentAlarmNotification/UpdateParentLossAlarm или вызываемом пути).");
    }

    [Fact]
    public void Alarm_channel_id_выбирается_по_IsGranted_и_совпадает_с_BuildParentAlarmNotification()
    {
        var service = AuditSourceText.Read(
            "src/BabyMonitor.Platform.Android/ForegroundServices/MonitoringForegroundService.cs");
        var methods = AuditSourceText.ExtractMethods(service);
        var createMethod = ExtractMethodSource(service, "private void CreateAlarmNotificationChannelApi26()");
        Assert.True(
            createMethod is not null,
            "MonitoringForegroundService: не найден метод CreateAlarmNotificationChannelApi26().");
        var createArguments = ExtractCallArguments(createMethod!, "new NotificationChannel(");
        Assert.True(
            createArguments.Count > 0 && !string.IsNullOrWhiteSpace(createArguments[0]),
            "CreateAlarmNotificationChannelApi26: не найден id канала в new NotificationChannel(...).");
        var channelIdExpression = createArguments[0];

        var buildMethod = ExtractMethodSource(service, "private Notification BuildParentAlarmNotificationApi26()");
        Assert.True(
            buildMethod is not null,
            "MonitoringForegroundService: не найден метод BuildParentAlarmNotificationApi26().");
        var builderArguments = ExtractCallArguments(buildMethod!, "new Notification.Builder(");
        Assert.True(
            builderArguments.Count >= 2 && !string.IsNullOrWhiteSpace(builderArguments[1]),
            "BuildParentAlarmNotificationApi26: не найден id канала в new Notification.Builder(this, id).");
        var builderIdExpression = builderArguments[1];

        var channelChoice = ResolveChannelIdChoice(channelIdExpression, createMethod!, methods);
        var builderChoice = ResolveChannelIdChoice(builderIdExpression, buildMethod!, methods);

        var violations = new List<string>();
        if (!HasTwoDistinctGrantBranches(channelChoice.Selection, methods))
        {
            violations.Add(
                $"CreateAlarmNotificationChannelApi26 использует id '{channelIdExpression}' без выбора " +
                "из двух разных id по IsGranted() (fallback и bypass)");
        }

        if (!string.Equals(channelChoice.Key, builderChoice.Key, StringComparison.Ordinal))
        {
            violations.Add(
                $"BuildParentAlarmNotificationApi26 использует другой id канала: " +
                $"'{builderIdExpression}' вместо '{channelIdExpression}'");
        }

        Assert.True(
            violations.Count == 0,
            "Alarm-канал должен иметь разные id без/с DND-bypass, выбранные по IsGranted(), " +
            "и BuildParentAlarmNotification должен использовать тот же id: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void ActionStop_явно_снимает_standalone_alarm_при_пустом__snapshot()
    {
        var service = AuditSourceText.Read(
            "src/BabyMonitor.Platform.Android/ForegroundServices/MonitoringForegroundService.cs");
        var onStart = AuditSourceText.TryExtractMethod(service, "public override StartCommandResult OnStartCommand(");
        Assert.True(onStart is not null, "MonitoringForegroundService: не найден метод OnStartCommand().");

        var actionStopCase = Regex.Match(
            onStart!,
            @"case\s+ActionStop\s*:\s*(?<body>.*?)\bbreak\s*;",
            RegexOptions.Singleline | RegexOptions.CultureInvariant);
        Assert.True(actionStopCase.Success, "OnStartCommand: не найдена ветка case ActionStop.");

        var branch = actionStopCase.Groups["body"].Value;
        var directCancel = Regex.IsMatch(
            branch,
            @"\bCancelAlarmNotificationOnly\s*\(\s*\)",
            RegexOptions.CultureInvariant);
        var explicitStop = Regex.IsMatch(
            branch,
            @"\bStopSession\s*\(\s*(?:explicitStop\s*:\s*)?true\s*\)",
            RegexOptions.CultureInvariant);

        var violations = new List<string>();
        if (!directCancel && !explicitStop)
        {
            violations.Add(
                "case ActionStop вызывает StopSession() без явного флага и не снимает standalone alarm " +
                "при _snapshot == null (экземпляр сервиса не bind-only)");
        }
        else if (!directCancel)
        {
            var stopSession = AuditSourceText.TryExtractMethod(service, "private void StopSession(bool ");
            if (stopSession is null)
            {
                violations.Add(
                    "ActionStop использует StopSession(explicitStop: true), но метод StopSession(bool explicitStop) не найден");
            }
            else
            {
                var openBrace = stopSession.IndexOf('{');
                var body = openBrace >= 0 ? stopSession[openBrace..] : stopSession;
                if (!Regex.IsMatch(
                        body,
                        @"\bif\s*\([^)]*\bexplicitStop\b|\bexplicitStop\b\s*\?|DismissParentAlarmOnStop\s*\([^)]*\bexplicitStop\b",
                        RegexOptions.CultureInvariant))
                {
                    violations.Add(
                        "StopSession(bool explicitStop) не использует explicitStop в условии/передаче, " +
                        "поэтому явный ActionStop не обходит проверку _snapshot");
                }

                if (!body.Contains("CancelAlarmNotificationOnly", StringComparison.Ordinal)
                    && !Regex.IsMatch(body, @"\bDismissParentAlarmOnStop\s*\(", RegexOptions.CultureInvariant))
                {
                    violations.Add(
                        "StopSession(bool explicitStop) не снимает alarm (нет CancelAlarmNotificationOnly/DismissParentAlarmOnStop)");
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            "Явный ActionStop из PairingActivity должен снимать standalone Parent alarm даже при _snapshot == null: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void OpenSettings_fallback_не_ведёт_на_NotificationListenerSettings()
    {
        var helper = AuditSourceText.Read(
            "src/BabyMonitor.Platform.Android/Notifications/AndroidNotificationPolicyAccess.cs");
        var method = AuditSourceText.TryExtractMethod(helper, "public bool OpenSettings()");
        Assert.True(method is not null, "AndroidNotificationPolicyAccess: не найден метод OpenSettings().");

        var violations = new List<string>();
        if (helper.Contains("ActionNotificationListenerSettings", StringComparison.Ordinal))
        {
            violations.Add(
                "AndroidNotificationPolicyAccess всё ещё использует Settings.ActionNotificationListenerSettings");
        }

        if (!Regex.IsMatch(
                method!,
                @"Action(?:App)?NotificationSettings|ActionApplicationDetailsSettings|BuildAppDetailsIntent|ActionApplicationSettings",
                RegexOptions.CultureInvariant))
        {
            violations.Add(
                "OpenSettings не содержит fallback на настройки уведомлений приложения/карточку приложения");
        }

        Assert.True(
            violations.Count == 0,
            "Fallback OpenSettings должен вести в настройки уведомлений/приложения, а не в NotificationListenerSettings: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void OnMediaSnapshotChanged_устаревший_callback_после_Stop_не_возвращает_Running()
    {
        var service = AuditSourceText.Read(
            "src/BabyMonitor.Platform.Android/ForegroundServices/MonitoringForegroundService.cs");
        var methods = AuditSourceText.ExtractMethods(service);
        var method = AuditSourceText.TryExtractMethod(service, "private void OnMediaSnapshotChanged(");
        Assert.True(method is not null, "MonitoringForegroundService: не найден OnMediaSnapshotChanged().");

        var callbackStart = method!.IndexOf("PostToMain", StringComparison.Ordinal);
        Assert.True(callbackStart >= 0, "OnMediaSnapshotChanged: не найден PostToMain-вызов главного callback.");

        var callbackBody = method[callbackStart..];
        var publishIndices = new[] { "PublishFailedMedia(", "PublishComposed(" }
            .Select(token => callbackBody.IndexOf(token, StringComparison.Ordinal))
            .Where(index => index >= 0)
            .ToList();
        Assert.True(publishIndices.Count > 0, "OnMediaSnapshotChanged: не найдена публикация снимка.");

        var firstPublish = publishIndices.Min();
        var guardPrefix = callbackBody[..firstPublish];
        var guarded = SessionGuardPattern.IsMatch(guardPrefix);

        if (!guarded)
        {
            foreach (Match call in AuditSourceText.CallPattern.Matches(guardPrefix))
            {
                var callee = call.Groups["callee"].Value;
                if (methods.TryGetValue(callee, out var calleeBody) && SessionGuardPattern.IsMatch(calleeBody))
                {
                    guarded = true;
                    break;
                }
            }
        }

        Assert.True(
            guarded,
            "Главный callback OnMediaSnapshotChanged должен до публикации Running проверить текущую " +
            "media-сессию/поколение (_mediaSession/_mediaGeneration/IsCurrentGeneration).");
    }

    private static string? ExtractMethodSource(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        if (start < 0)
        {
            return null;
        }

        var brace = source.IndexOf('{', start);
        var arrow = source.IndexOf("=>", start, StringComparison.Ordinal);
        if (arrow >= 0 && (brace < 0 || arrow < brace))
        {
            var semicolon = source.IndexOf(';', arrow);
            return semicolon < 0 ? null : source[start..(semicolon + 1)];
        }

        return AuditSourceText.TryExtractMethod(source, signature);
    }

    private static IReadOnlyList<string> ExtractCallArguments(string source, string callMarker)
    {
        var markerIndex = source.IndexOf(callMarker, StringComparison.Ordinal);
        if (markerIndex < 0 || callMarker.Length == 0 || callMarker[^1] != '(')
        {
            return [];
        }

        var openParen = markerIndex + callMarker.Length - 1;
        var closeParen = AuditSourceText.FindMatchingDelimiterIndex(source, openParen, '(', ')');
        if (closeParen < 0)
        {
            return [];
        }

        var arguments = new List<string>();
        var start = openParen + 1;
        var depth = 0;
        var inString = false;
        var inChar = false;
        for (var index = start; index <= closeParen; index++)
        {
            var current = index == closeParen ? ',' : source[index];
            if (inString)
            {
                if (current == '\\')
                {
                    index++;
                }
                else if (current == '"')
                {
                    inString = false;
                }

                continue;
            }

            if (inChar)
            {
                if (current == '\\')
                {
                    index++;
                }
                else if (current == '\'')
                {
                    inChar = false;
                }

                continue;
            }

            if (current == '"')
            {
                inString = true;
                continue;
            }

            if (current == '\'')
            {
                inChar = true;
                continue;
            }

            if (current is '(' or '[' or '{')
            {
                depth++;
                continue;
            }

            if (current is ')' or ']' or '}')
            {
                depth--;
                continue;
            }

            if (current == ',' && depth == 0)
            {
                arguments.Add(source[start..index].Trim());
                start = index + 1;
            }
        }

        return arguments;
    }

    private static ChannelIdChoice ResolveChannelIdChoice(
        string expression,
        string scope,
        IReadOnlyDictionary<string, string> methods,
        int depth = 0)
    {
        var normalizedExpression = expression.Trim();
        if (depth > 6 || normalizedExpression.Length == 0)
        {
            return new ChannelIdChoice(normalizedExpression, normalizedExpression);
        }

        if (Regex.IsMatch(normalizedExpression, @"^[A-Za-z_]\w*$", RegexOptions.CultureInvariant))
        {
            var assignment = Regex.Match(
                scope,
                $@"\b{Regex.Escape(normalizedExpression)}\s*=(?!=)\s*(?<rhs>[^;]+);",
                RegexOptions.Singleline | RegexOptions.CultureInvariant);
            if (assignment.Success)
            {
                return ResolveChannelIdChoice(
                    assignment.Groups["rhs"].Value,
                    scope,
                    methods,
                    depth + 1);
            }

            return new ChannelIdChoice(normalizedExpression, normalizedExpression);
        }

        var methodCall = Regex.Match(
            normalizedExpression,
            @"^(?:this\.)?(?<name>[A-Za-z_]\w*)\s*\([^)]*\)$",
            RegexOptions.CultureInvariant);
        if (methodCall.Success)
        {
            var methodName = methodCall.Groups["name"].Value;
            if (methods.TryGetValue(methodName, out var methodBody))
            {
                return new ChannelIdChoice("method:" + methodName, methodBody);
            }
        }

        return new ChannelIdChoice(
            Regex.Replace(normalizedExpression, @"\s+", " ").Trim(),
            normalizedExpression);
    }

    private static bool HasTwoDistinctGrantBranches(
        string selection,
        IReadOnlyDictionary<string, string> methods)
    {
        if (!DependsOnIsGranted(selection, methods))
        {
            return false;
        }

        foreach (Match ternary in Regex.Matches(
                     selection,
                     @"(?<condition>.*?)\?(?!\.|\?)(?<whenTrue>[^:;{}]+):(?<whenFalse>[^;{}]+)",
                     RegexOptions.Singleline | RegexOptions.CultureInvariant))
        {
            if (!DependsOnIsGranted(ternary.Groups["condition"].Value, methods))
            {
                continue;
            }

            var whenTrue = NormalizeExpression(ternary.Groups["whenTrue"].Value);
            var whenFalse = NormalizeExpression(ternary.Groups["whenFalse"].Value);
            if (whenTrue.Length > 0
                && whenFalse.Length > 0
                && !string.Equals(whenTrue, whenFalse, StringComparison.Ordinal))
            {
                return true;
            }
        }

        var returns = Regex.Matches(selection, @"\breturn\s+(?<value>[^;]+);", RegexOptions.CultureInvariant)
            .Cast<Match>()
            .Select(match => NormalizeExpression(match.Groups["value"].Value))
            .Where(value => value.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (returns.Count >= 2)
        {
            return true;
        }

        var assignments = Regex.Matches(
                selection,
                @"\b(?<name>[A-Za-z_]\w*)\s*=(?!=)\s*(?<value>[^;]+);",
                RegexOptions.CultureInvariant)
            .Cast<Match>()
            .Select(match => NormalizeExpression(match.Groups["value"].Value))
            .Where(value => value.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        return assignments.Count >= 2;
    }

    private static bool DependsOnIsGranted(
        string text,
        IReadOnlyDictionary<string, string> methods)
    {
        if (Regex.IsMatch(text, @"\bIsGranted\s*\(\s*\)", RegexOptions.CultureInvariant))
        {
            return true;
        }

        foreach (Match call in Regex.Matches(
                     text,
                     @"\b(?<callee>[A-Za-z_]\w*)\s*\(",
                     RegexOptions.CultureInvariant))
        {
            var callee = call.Groups["callee"].Value;
            if (string.Equals(callee, "IsGranted", StringComparison.Ordinal))
            {
                continue;
            }

            if (methods.TryGetValue(callee, out var body)
                && Regex.IsMatch(body, @"\bIsGranted\s*\(\s*\)", RegexOptions.CultureInvariant))
            {
                return true;
            }
        }

        return false;
    }

    private static string NormalizeExpression(string expression) =>
        Regex.Replace(expression, @"\s+", " ").Trim();

    private sealed record ChannelIdChoice(string Key, string Selection);
}

/// <summary>
/// Разбор исходников для architecture guard-тестов зоны D: чтение без комментариев,
/// извлечение методов и проверка, что вызов находится внутри Task.Run/StartNew.
/// </summary>
internal static class AuditSourceText
{
    private static readonly Regex MethodDeclarationPattern = new(
        @"(?:private|public|internal|protected)\s+(?:static\s+)?(?:async\s+)?(?:override\s+)?[^\r\n;{}]*?\b(?<name>[A-Za-z_]\w*)\s*\([^;{}]*?\)\s*(?:where\s+[^\{]+)?\{",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.Singleline);

    private static readonly Regex ExpressionMethodPattern = new(
        @"(?:private|public|internal|protected)\s+(?:static\s+)?(?:async\s+)?(?:override\s+)?[^\r\n;{}]*?\b(?<name>[A-Za-z_]\w*)\s*\([^;{}]*?\)\s*(?:where\s+[^\{;]+)?=>[^;]*;",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.Singleline);

    private static readonly Regex OffloadPattern = new(
        @"(?:Task\.Run|Task\.Factory\.StartNew|ThreadPool\.QueueUserWorkItem)\s*(?:<[^>()]+>)?\s*\(",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    internal static readonly Regex CallPattern = new(
        @"(?<![\w.])(?<callee>[A-Za-z_]\w*)\s*\(",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static string Read(string relativePath) =>
        StripComments(File.ReadAllText(ArchitectureTestSupport.GetPathFromRoot(relativePath), Encoding.UTF8));

    public static string StripComments(string source)
    {
        var lines = source.Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            var trimmed = lines[index].TrimStart();
            if (trimmed.StartsWith("//", StringComparison.Ordinal)
                || trimmed.StartsWith("*", StringComparison.Ordinal)
                || trimmed.StartsWith("/*", StringComparison.Ordinal))
            {
                lines[index] = string.Empty;
            }
        }

        return string.Join('\n', lines);
    }

    public static int FindMatchingDelimiterIndex(string source, int openIndex, char open, char close) =>
        FindMatchingDelimiter(source, openIndex, open, close);

    public static string? TryExtractBracedBlock(string source, int openBraceIndex)
    {
        if (openBraceIndex < 0
            || openBraceIndex >= source.Length
            || source[openBraceIndex] != '{')
        {
            return null;
        }

        var closeBrace = FindMatchingDelimiter(source, openBraceIndex, '{', '}');
        return closeBrace < 0 ? null : source[openBraceIndex..(closeBrace + 1)];
    }

    public static IReadOnlyList<IfStatement> ExtractIfStatements(string source)
    {
        var statements = new List<IfStatement>();
        foreach (Match match in Regex.Matches(source, @"\bif\s*\(", RegexOptions.CultureInvariant))
        {
            var openParen = match.Index + match.Length - 1;
            var closeParen = FindMatchingDelimiter(source, openParen, '(', ')');
            if (closeParen < 0)
            {
                continue;
            }

            var condition = source[(openParen + 1)..closeParen];
            var cursor = closeParen + 1;
            while (cursor < source.Length && char.IsWhiteSpace(source[cursor]))
            {
                cursor++;
            }

            string? body = null;
            if (cursor < source.Length && source[cursor] == '{')
            {
                body = TryExtractBracedBlock(source, cursor);
            }
            else
            {
                var semicolon = source.IndexOf(';', cursor);
                if (semicolon >= 0)
                {
                    body = source[cursor..(semicolon + 1)];
                }
            }

            if (body is not null)
            {
                statements.Add(new IfStatement(match.Index, condition, body));
            }
        }

        return statements;
    }

    public static string? TryExtractMethod(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        if (start < 0)
        {
            return null;
        }

        var openBrace = source.IndexOf('{', start);
        if (openBrace < 0)
        {
            return null;
        }

        var closeBrace = FindMatchingDelimiter(source, openBrace, '{', '}');
        return closeBrace < 0 ? null : source[start..(closeBrace + 1)];
    }

    public readonly record struct IfStatement(int Index, string Condition, string Body);

    public static IReadOnlyDictionary<string, string> ExtractMethods(string source)
    {
        var methods = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match match in MethodDeclarationPattern.Matches(source))
        {
            var openBrace = match.Index + match.Length - 1;
            var closeBrace = FindMatchingDelimiter(source, openBrace, '{', '}');
            if (closeBrace < 0)
            {
                continue;
            }

            methods[match.Groups["name"].Value] = source[match.Index..(closeBrace + 1)];
        }

        foreach (Match match in ExpressionMethodPattern.Matches(source))
        {
            methods.TryAdd(match.Groups["name"].Value, match.Value);
        }

        return methods;
    }

    public static bool IsReachableMethodMatching(
        IReadOnlyDictionary<string, string> methods,
        string entryMethodName,
        Func<string, bool> predicate)
    {
        if (!methods.TryGetValue(entryMethodName, out var entryBody))
        {
            return false;
        }

        if (predicate(entryBody))
        {
            return true;
        }

        var visited = new HashSet<string>(StringComparer.Ordinal) { entryMethodName };
        var queue = new Queue<string>();
        EnqueueCallees(entryBody, methods, visited, queue);

        while (queue.Count > 0)
        {
            var name = queue.Dequeue();
            if (!methods.TryGetValue(name, out var body))
            {
                continue;
            }

            if (predicate(body))
            {
                return true;
            }

            EnqueueCallees(body, methods, visited, queue);
        }

        return false;
    }

    public static int FindEarliestIndex(string source, params string[] patterns)
    {
        var result = -1;
        foreach (var pattern in patterns)
        {
            var match = Regex.Match(source, pattern, RegexOptions.CultureInvariant);
            if (match.Success && (result < 0 || match.Index < result))
            {
                result = match.Index;
            }
        }

        return result;
    }

    public static IReadOnlyList<int> FindAllIndices(string source, string value)
    {
        var indices = new List<int>();
        var searchIndex = 0;
        while ((searchIndex = source.IndexOf(value, searchIndex, StringComparison.Ordinal)) >= 0)
        {
            indices.Add(searchIndex);
            searchIndex += value.Length;
        }

        return indices;
    }

    public static bool IsInsideOffload(string source, int index)
    {
        foreach (Match match in OffloadPattern.Matches(source))
        {
            var openParen = match.Index + match.Length - 1;
            var closeParen = FindMatchingDelimiter(source, openParen, '(', ')');
            if (closeParen > openParen && index > openParen && index < closeParen)
            {
                return true;
            }
        }

        return false;
    }

    public static int GetLineNumber(string source, int index)
    {
        var line = 1;
        for (var position = 0; position < index && position < source.Length; position++)
        {
            if (source[position] == '\n')
            {
                line++;
            }
        }

        return line;
    }

    private static void EnqueueCallees(
        string body,
        IReadOnlyDictionary<string, string> methods,
        ISet<string> visited,
        Queue<string> queue)
    {
        foreach (Match call in CallPattern.Matches(body))
        {
            var callee = call.Groups["callee"].Value;
            if (methods.ContainsKey(callee) && visited.Add(callee))
            {
                queue.Enqueue(callee);
            }
        }
    }

    private static int FindMatchingDelimiter(string source, int openIndex, char open, char close)
    {
        var depth = 0;
        var inString = false;
        var inVerbatimString = false;
        var inChar = false;

        for (var index = openIndex; index < source.Length; index++)
        {
            var current = source[index];
            if (inString)
            {
                if (inVerbatimString)
                {
                    if (current == '"')
                    {
                        if (index + 1 < source.Length && source[index + 1] == '"')
                        {
                            index++;
                        }
                        else
                        {
                            inString = false;
                            inVerbatimString = false;
                        }
                    }
                }
                else if (current == '\\')
                {
                    index++;
                }
                else if (current == '"')
                {
                    inString = false;
                }

                continue;
            }

            if (inChar)
            {
                if (current == '\\')
                {
                    index++;
                }
                else if (current == '\'')
                {
                    inChar = false;
                }

                continue;
            }

            if (current == '@' && index + 1 < source.Length && source[index + 1] == '"')
            {
                inString = true;
                inVerbatimString = true;
                index++;
                continue;
            }

            if (current == '"')
            {
                inString = true;
                continue;
            }

            if (current == '\'')
            {
                inChar = true;
                continue;
            }

            if (current == '/' && index + 1 < source.Length && source[index + 1] == '/')
            {
                while (index < source.Length && source[index] != '\n')
                {
                    index++;
                }

                continue;
            }

            if (current == open)
            {
                depth++;
            }
            else if (current == close)
            {
                depth--;
                if (depth == 0)
                {
                    return index;
                }
            }
        }

        return -1;
    }
}
