using System.Xml.Linq;

namespace BabyMonitor.Architecture.Tests;

/// <summary>
/// Guard-тест Task 22 (F41): строки ошибок выбора доверенного peer в
/// <c>src/BabyMonitor.App/Resources/values/strings.xml</c> существуют и не пусты, а
/// <c>MediaSessionFactory</c> ссылается на них через <c>Resource.String.*</c>.
/// </summary>
public sealed class MediaSessionFactoryStringResourceTests
{
    [Fact]
    public void Строки_ошибок_выбора_peer_объявлены_в_strings_xml()
    {
        var strings = LoadStrings();

        foreach (var name in new[] { "media_session_no_trusted_peer", "media_session_multiple_trusted_peers" })
        {
            Assert.True(
                strings.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value),
                $"strings.xml: нет строки {name}.");
        }
    }

    [Fact]
    public void MediaSessionFactory_ссылается_на_строки_ошибок_выбора_peer()
    {
        var source = File.ReadAllText(
            ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/Composition/MediaSessionFactory.cs"));

        Assert.Contains("Resource.String.media_session_no_trusted_peer", source, StringComparison.Ordinal);
        Assert.Contains("Resource.String.media_session_multiple_trusted_peers", source, StringComparison.Ordinal);
    }

    private static Dictionary<string, string> LoadStrings()
    {
        var path = ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/Resources/values/strings.xml");
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var element in XDocument.Load(path).Descendants().Where(e => e.Name.LocalName == "string"))
        {
            var name = (string?)element.Attribute("name");
            if (!string.IsNullOrWhiteSpace(name))
            {
                result[name] = element.Value;
            }
        }

        return result;
    }
}
