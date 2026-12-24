using System.Net;
using BabyMonitor.Application.Updates;
using BabyMonitor.Infrastructure.Updates;

namespace BabyMonitor.Infrastructure.Tests.Updates;

/// <summary>
/// Тесты политики redirect обновлений: каждый промежуточный адрес проверяется по HTTPS/allowlist
/// до выполнения следующего запроса, разрешённый redirect преследуется вручную.
/// </summary>
public sealed class UpdateRedirectHardeningTests
{
    [Fact]
    public async Task I08_промежуточный_разрешённый_redirect_манифеста_преследуется_вручную()
    {
        var apkBytes = UpdateTestData.CreateApkBytes(256);
        var json = UpdateTestData.CreateManifestJson(apkBytes);
        var handler = new FakeHttpMessageHandler((request, _) =>
        {
            if (request.RequestUri!.AbsoluteUri == GitHubReleaseUpdateSource.ManifestUrl)
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                redirect.Headers.Location = new Uri("https://release-assets.githubusercontent.com/update-manifest.json");
                return Task.FromResult(redirect);
            }

            return Task.FromResult(UpdateTestData.JsonResponse(json));
        });
        using var httpClient = new HttpClient(handler);
        var source = new GitHubReleaseUpdateSource(httpClient);

        var result = await source.GetLatestManifestAsync(CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error?.Code);
        Assert.Equal(2, handler.CallCount);
        Assert.Equal(
            "https://release-assets.githubusercontent.com/update-manifest.json",
            handler.Requests[1].RequestUri!.AbsoluteUri);
    }

    [Fact]
    public async Task I08_промежуточный_запрещённый_redirect_не_выполняет_запрос_к_чужому_хосту()
    {
        var handler = new FakeHttpMessageHandler((_, _) =>
        {
            var redirect = new HttpResponseMessage(HttpStatusCode.Found);
            redirect.Headers.Location = new Uri("https://evil.example/update-manifest.json");
            return Task.FromResult(redirect);
        });
        using var httpClient = new HttpClient(handler);
        var source = new GitHubReleaseUpdateSource(httpClient);

        var result = await source.GetLatestManifestAsync(CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(AppUpdateErrorCodes.Network, result.Error!.Code);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task I08_промежуточный_запрещённый_redirect_apk_не_выполняет_запрос_к_чужому_хосту()
    {
        var apkBytes = UpdateTestData.CreateApkBytes(512);
        var manifest = UpdateTestData.CreateManifest(apkBytes);
        var handler = new FakeHttpMessageHandler((_, _) =>
        {
            var redirect = new HttpResponseMessage(HttpStatusCode.Found);
            redirect.Headers.Location = new Uri("https://evil.example/BabyMonitor-0.5.1.apk");
            return Task.FromResult(redirect);
        });
        using var httpClient = new HttpClient(handler);
        using var cache = new TempCacheDirectory();
        var downloader = new ApkUpdateDownloader(httpClient, cache.Path);

        var result = await downloader.DownloadAsync(manifest, null, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(AppUpdateErrorCodes.DownloadFailed, result.Error!.Code);
        Assert.Equal(1, handler.CallCount);
        Assert.Empty(cache.GetFileNames());
    }

    [Fact]
    public async Task I08_промежуточный_downgrade_redirect_манифеста_не_выполняет_запрос()
    {
        var handler = new FakeHttpMessageHandler((_, _) =>
        {
            var redirect = new HttpResponseMessage(HttpStatusCode.Found);
            redirect.Headers.Location = new Uri("http://github.com/Dzirt089/baby-monitor/releases/latest/download/update-manifest.json");
            return Task.FromResult(redirect);
        });
        using var httpClient = new HttpClient(handler);
        var source = new GitHubReleaseUpdateSource(httpClient);

        var result = await source.GetLatestManifestAsync(CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(AppUpdateErrorCodes.Network, result.Error!.Code);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task I08_промежуточный_downgrade_redirect_apk_не_выполняет_запрос()
    {
        var apkBytes = UpdateTestData.CreateApkBytes(512);
        var manifest = UpdateTestData.CreateManifest(apkBytes);
        var handler = new FakeHttpMessageHandler((_, _) =>
        {
            var redirect = new HttpResponseMessage(HttpStatusCode.Found);
            redirect.Headers.Location = new Uri("http://release-assets.githubusercontent.com/BabyMonitor-0.5.1.apk");
            return Task.FromResult(redirect);
        });
        using var httpClient = new HttpClient(handler);
        using var cache = new TempCacheDirectory();
        var downloader = new ApkUpdateDownloader(httpClient, cache.Path);

        var result = await downloader.DownloadAsync(manifest, null, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(AppUpdateErrorCodes.DownloadFailed, result.Error!.Code);
        Assert.Equal(1, handler.CallCount);
        Assert.Empty(cache.GetFileNames());
    }
}
