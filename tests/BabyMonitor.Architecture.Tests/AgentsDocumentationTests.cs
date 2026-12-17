using System.Xml.Linq;

namespace BabyMonitor.Architecture.Tests;

/// <summary>
/// Процессный AGENTS.md в корне репозитория: короткие триггеры и ссылки на
/// MOBILE.md/prompts.md. Подробный гайд вынесен в AGENTS_baby_monitor.md.
/// </summary>
public sealed class AgentsDocumentationTests
{
    private const string AgentsFileName = "AGENTS.md";

    private const string MobileFileName = "MOBILE.md";

    private const string DetailedGuideFileName = "AGENTS_baby_monitor.md";

    private const string BuildPropsFileName = "Directory.Build.props";

    private const string LegacyTriggerPhrase = "прочитай `backend.md` целиком";

    [Fact]
    public void AGENTS_md_находится_в_корне_репозитория()
    {
        var agentsPath = ArchitectureTestSupport.GetPathFromRoot(AgentsFileName);

        Assert.True(File.Exists(agentsPath), $"В корне репозитория отсутствует обязательный файл {AgentsFileName}: {agentsPath}.");
    }

    [Fact]
    public void AGENTS_baby_monitor_md_находится_в_корне_репозитория()
    {
        var guidePath = ArchitectureTestSupport.GetPathFromRoot(DetailedGuideFileName);

        Assert.True(
            File.Exists(guidePath),
            $"В корне репозитория отсутствует обязательный файл {DetailedGuideFileName}: {guidePath}.");
    }

    [Theory]
    [InlineData("## Шесть триггеров")]
    [InlineData("backend.md")]
    [InlineData("prompts.md")]
    public void AGENTS_md_содержит_маркер_процесса(string marker)
    {
        var agentsPath = ArchitectureTestSupport.GetPathFromRoot(AgentsFileName);
        Assert.True(File.Exists(agentsPath), $"В корне репозитория отсутствует обязательный файл {AgentsFileName}: {agentsPath}.");

        var content = File.ReadAllText(agentsPath);

        Assert.True(
            content.Contains(marker, StringComparison.Ordinal),
            $"В {AgentsFileName} ({agentsPath}) отсутствует маркер процесса '{marker}'.");
    }

    [Theory]
    [InlineData("## 5. Архитектура")]
    [InlineData("## 15. Тестирование")]
    [InlineData("## 20. Безусловно запрещено")]
    [InlineData("## 21. Definition of Done")]
    public void AGENTS_baby_monitor_md_содержит_маркер_ключевого_раздела(string marker)
    {
        var guidePath = ArchitectureTestSupport.GetPathFromRoot(DetailedGuideFileName);
        Assert.True(
            File.Exists(guidePath),
            $"В корне репозитория отсутствует обязательный файл {DetailedGuideFileName}: {guidePath}.");

        var content = File.ReadAllText(guidePath);

        Assert.True(
            content.Contains(marker, StringComparison.Ordinal),
            $"В {DetailedGuideFileName} ({guidePath}) отсутствует маркер ключевого раздела '{marker}'.");
    }

    [Fact]
    public void AGENTS_md_указывает_на_мобильные_правила_MOBILE_md()
    {
        var agentsPath = ArchitectureTestSupport.GetPathFromRoot(AgentsFileName);
        Assert.True(File.Exists(agentsPath), $"В корне репозитория отсутствует обязательный файл {AgentsFileName}: {agentsPath}.");

        var content = File.ReadAllText(agentsPath);

        Assert.True(
            content.Contains(MobileFileName, StringComparison.Ordinal),
            $"В {AgentsFileName} ({agentsPath}) нет ссылки на {MobileFileName}: триггеры должны указывать на мобильные правила.");

        Assert.False(
            content.Contains(LegacyTriggerPhrase, StringComparison.Ordinal),
            $"В {AgentsFileName} ({agentsPath}) остался триггер '{LegacyTriggerPhrase}': правила кода — в {MobileFileName}, а не в backend.md.");

        var triggerLine = content
            .Split('\n')
            .FirstOrDefault(line => line.TrimStart().StartsWith("1.", StringComparison.Ordinal));

        Assert.True(
            triggerLine is not null,
            $"В {AgentsFileName} ({agentsPath}) не найден триггер 1.");

        Assert.True(
            triggerLine!.Contains(MobileFileName, StringComparison.Ordinal),
            $"Триггер 1 в {AgentsFileName} ({agentsPath}) не ссылается на {MobileFileName}: '{triggerLine!.Trim()}'.");
    }

    [Fact]
    public void MOBILE_md_содержит_ключевые_разделы_мобильных_правил()
    {
        var mobilePath = ArchitectureTestSupport.GetPathFromRoot(MobileFileName);
        Assert.True(File.Exists(mobilePath), $"В корне репозитория отсутствует обязательный файл {MobileFileName}: {mobilePath}.");

        var content = File.ReadAllText(mobilePath);

        string[] requiredMarkers =
        [
            "## 2. Слои и зависимости",
            "## 3. Android и жизненный цикл",
            "## 4. C#/.NET стиль",
            "## 6. Тесты и проверки",
        ];

        foreach (var marker in requiredMarkers)
        {
            Assert.True(
                content.Contains(marker, StringComparison.Ordinal),
                $"В {MobileFileName} ({mobilePath}) отсутствует маркер ключевого раздела '{marker}'.");
        }

        var statesBackendNotApplicable =
            content.Contains("не применяются", StringComparison.Ordinal) ||
            content.Contains("не применяется", StringComparison.Ordinal);

        Assert.True(
            statesBackendNotApplicable,
            $"В {MobileFileName} ({mobilePath}) нет явного указания, что правила backend.md к мобильному проекту не применяются.");
    }

    [Fact]
    public void Сборка_включает_анализаторы_и_проверку_стиля()
    {
        var buildPropsPath = ArchitectureTestSupport.GetPathFromRoot(BuildPropsFileName);
        Assert.True(File.Exists(buildPropsPath), $"В корне репозитория отсутствует обязательный файл {BuildPropsFileName}: {buildPropsPath}.");

        var document = ArchitectureTestSupport.LoadXml(BuildPropsFileName);
        var propertyGroups = document.Root?.Elements().Where(element => element.Name.LocalName == "PropertyGroup").ToList() ?? [];

        Assert.True(propertyGroups.Count > 0, $"В {BuildPropsFileName} ({buildPropsPath}) нет ни одного PropertyGroup.");

        Assert.True(
            ContainsPropertyValue(propertyGroups, "EnableNETAnalyzers", "true"),
            $"В {BuildPropsFileName} ({buildPropsPath}) не включён EnableNETAnalyzers=true.");

        Assert.True(
            ContainsPropertyValue(propertyGroups, "EnforceCodeStyleInBuild", "true"),
            $"В {BuildPropsFileName} ({buildPropsPath}) не включён EnforceCodeStyleInBuild=true.");
    }

    [Theory]
    [InlineData(".github/workflows/ci.yml")]
    [InlineData(".github/workflows/release.yml")]
    public void Workflow_проверяет_форматирование(string relativeWorkflowPath)
    {
        var workflowPath = ArchitectureTestSupport.GetPathFromRoot(relativeWorkflowPath);
        Assert.True(File.Exists(workflowPath), $"В репозитории отсутствует обязательный workflow: {workflowPath}.");

        var content = File.ReadAllText(workflowPath);

        const string formatGate = "dotnet format BabyMonitor.slnx --verify-no-changes --no-restore";
        Assert.True(
            content.Contains(formatGate, StringComparison.Ordinal),
            $"В {relativeWorkflowPath} ({workflowPath}) нет шага '{formatGate}'.");
    }

    private static bool ContainsPropertyValue(
        IEnumerable<XElement> propertyGroups,
        string propertyName,
        string expectedValue)
    {
        foreach (var propertyGroup in propertyGroups)
        {
            var property = propertyGroup.Elements().FirstOrDefault(element => element.Name.LocalName == propertyName);
            if (property is not null &&
                string.Equals(property.Value.Trim(), expectedValue, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
