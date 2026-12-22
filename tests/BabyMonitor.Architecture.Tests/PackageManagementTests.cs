using System.Xml.Linq;

namespace BabyMonitor.Architecture.Tests;

/// <summary>Центральное управление версиями NuGet-пакетов через Directory.Packages.props.</summary>
public sealed class PackageManagementTests
{
    private static readonly string[] TestProjectNames =
    [
        "BabyMonitor.Domain.Tests",
        "BabyMonitor.Application.Tests",
        "BabyMonitor.Architecture.Tests",
        "BabyMonitor.Infrastructure.Tests",
    ];

    private static readonly string[] PrivateTestPackages =
    [
        "coverlet.collector",
        "xunit.runner.visualstudio",
    ];

    [Fact]
    public void Directory_Packages_props_включает_центральное_управление_версиями()
    {
        var propertiesPath = ArchitectureTestSupport.GetPathFromRoot("Directory.Packages.props");
        Assert.True(File.Exists(propertiesPath), $"Файл центральных версий пакетов не найден: {propertiesPath}.");

        var actualValue = ArchitectureTestSupport.LoadXml("Directory.Packages.props")
            .Descendants()
            .FirstOrDefault(element => element.Name.LocalName == "ManagePackageVersionsCentrally")
            ?.Value.Trim();

        Assert.True(
            string.Equals(actualValue, "true", StringComparison.OrdinalIgnoreCase),
            $"Directory.Packages.props ({propertiesPath}): ожидалось ManagePackageVersionsCentrally=true, " +
            $"фактически {actualValue ?? "<не задано>"}.");
    }

    [Fact]
    public void Ни_один_csproj_не_задаёт_версию_PackageReference()
    {
        var root = ArchitectureTestSupport.FindRepositoryRoot();
        var violations = new List<string>();

        foreach (var projectPath in ArchitectureTestSupport.FindProjectFiles())
        {
            var relativePath = Path.GetRelativePath(root, projectPath).Replace('\\', '/');
            violations.AddRange(PackageReferenceVersionRules.FindViolations(XDocument.Load(projectPath), relativePath));
        }

        Assert.True(
            violations.Count == 0,
            "Версии пакетов задаются только в Directory.Packages.props (ManagePackageVersionsCentrally=true): " +
            string.Join("; ", violations));
    }

    [Fact]
    public void Правило_ловит_VersionOverride_и_вложенные_Version_элементы_PackageReference()
    {
        var document = XDocument.Parse("""
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <PackageReference Include="AttributeOverride" VersionOverride="1.0.0" />
                <PackageReference Include="NestedVersion">
                  <Version>2.0.0</Version>
                </PackageReference>
                <PackageReference Include="NestedOverride">
                  <VersionOverride>3.0.0</VersionOverride>
                </PackageReference>
                <PackageReference Include="Allowed" />
                <PackageReference Include="AllowedWithPrivateAssets">
                  <PrivateAssets>all</PrivateAssets>
                </PackageReference>
              </ItemGroup>
            </Project>
            """);

        var violations = PackageReferenceVersionRules.FindViolations(document, "synthetic.csproj");

        Assert.Equal(3, violations.Count);
        Assert.Contains(violations, item => item.Contains("AttributeOverride", StringComparison.Ordinal) && item.Contains("VersionOverride", StringComparison.Ordinal));
        Assert.Contains(violations, item => item.Contains("NestedVersion", StringComparison.Ordinal) && item.Contains("<Version>", StringComparison.Ordinal));
        Assert.Contains(violations, item => item.Contains("NestedOverride", StringComparison.Ordinal) && item.Contains("<VersionOverride>", StringComparison.Ordinal));
    }

    [Fact]
    public void Тестовые_пакеты_имеют_PrivateAssets_all()
    {
        var violations = new List<string>();

        foreach (var projectName in TestProjectNames)
        {
            var projectPath = ArchitectureTestSupport.GetProjectFullPath(projectName);
            var packageReferences = XDocument.Load(projectPath)
                .Descendants()
                .Where(element => element.Name.LocalName == "PackageReference")
                .ToList();

            foreach (var packageName in PrivateTestPackages)
            {
                var packageReference = packageReferences.FirstOrDefault(
                    element => string.Equals((string?)element.Attribute("Include"), packageName, StringComparison.Ordinal));

                if (packageReference is null)
                {
                    violations.Add($"{projectName}.csproj: отсутствует PackageReference '{packageName}'");
                    continue;
                }

                var privateAssets = (string?)packageReference.Attribute("PrivateAssets");
                if (!string.Equals(privateAssets, "all", StringComparison.OrdinalIgnoreCase))
                {
                    violations.Add(
                        $"{projectName}.csproj ({projectPath}): '{packageName}' имеет PrivateAssets='{privateAssets ?? "<не задано>"}' вместо 'all'");
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            "Тестовые пакеты coverlet.collector и xunit.runner.visualstudio должны иметь PrivateAssets=\"all\": " +
            string.Join("; ", violations));
    }
}

internal static class PackageReferenceVersionRules
{
    public static IReadOnlyList<string> FindViolations(XDocument project, string projectLabel)
    {
        ArgumentNullException.ThrowIfNull(project);
        var violations = new List<string>();

        foreach (var packageReference in project.Descendants().Where(element => element.Name.LocalName == "PackageReference"))
        {
            var include = (string?)packageReference.Attribute("Include") ?? "<без Include>";
            var version = (string?)packageReference.Attribute("Version");
            if (version is not null)
            {
                violations.Add($"{projectLabel}: PackageReference '{include}' с Version='{version}'");
            }

            var versionOverride = (string?)packageReference.Attribute("VersionOverride");
            if (versionOverride is not null)
            {
                violations.Add($"{projectLabel}: PackageReference '{include}' с VersionOverride='{versionOverride}'");
            }

            foreach (var child in packageReference.Elements().Where(element => element.Name.LocalName is "Version" or "VersionOverride"))
            {
                violations.Add($"{projectLabel}: PackageReference '{include}' содержит вложенный <{child.Name.LocalName}>");
            }
        }

        return violations;
    }
}
