namespace BabyMonitor.Architecture.Tests;

/// <summary>
/// Процессный AGENTS.md в корне репозитория: короткие триггеры и ссылки на
/// backend.md/prompts.md. Подробный гайд вынесен в AGENTS_baby_monitor.md.
/// </summary>
public sealed class AgentsDocumentationTests
{
    private const string AgentsFileName = "AGENTS.md";

    private const string DetailedGuideFileName = "AGENTS_baby_monitor.md";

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
}
