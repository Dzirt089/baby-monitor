using BabyMonitor.Application.Updates;

namespace BabyMonitor.Application.Tests.Updates;

/// <summary>
/// Ссылка на страницу последнего релиза для окна «О программе» и шаринга: абсолютный https-адрес
/// GitHub Releases репозитория Dzirt089/baby-monitor без хвостового слэша и мусора в пути.
/// </summary>
public sealed class AppUpdateLinksTests
{
    private const string ExpectedLatestReleasePageUrl =
        "https://github.com/Dzirt089/baby-monitor/releases/latest";

    [Fact]
    public void LatestReleasePageUrl_указывает_на_страницу_последнего_релиза()
    {
        Assert.Equal(ExpectedLatestReleasePageUrl, AppUpdateLinks.LatestReleasePageUrl);
    }

    [Fact]
    public void LatestReleasePageUrl_абсолютный_https_github_с_путём_releases_latest()
    {
        const string trailingSlash = "/";
        const string queryMarker = "?";
        const string fragmentMarker = "#";
        const string expectedPath = "/Dzirt089/baby-monitor/releases/latest";
        const string expectedPathSuffix = "/releases/latest";

        var value = AppUpdateLinks.LatestReleasePageUrl;

        Assert.False(string.IsNullOrWhiteSpace(value), "LatestReleasePageUrl не должен быть пустым.");
        Assert.True(
            Uri.TryCreate(value, UriKind.Absolute, out var uri),
            $"LatestReleasePageUrl=\"{value}\" должен быть абсолютным URL.");
        Assert.Equal(Uri.UriSchemeHttps, uri!.Scheme);
        Assert.Equal("github.com", uri.Host);
        Assert.Equal(expectedPath, uri.AbsolutePath);
        Assert.EndsWith(expectedPathSuffix, uri.AbsolutePath, StringComparison.Ordinal);
        Assert.False(
            value.EndsWith(trailingSlash, StringComparison.Ordinal),
            $"LatestReleasePageUrl=\"{value}\" не должен заканчиваться хвостовым слэшем.");
        Assert.DoesNotContain(queryMarker, value, StringComparison.Ordinal);
        Assert.DoesNotContain(fragmentMarker, value, StringComparison.Ordinal);
    }
}
