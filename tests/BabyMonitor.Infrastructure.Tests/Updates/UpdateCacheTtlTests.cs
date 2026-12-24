using BabyMonitor.Application.Updates;
using BabyMonitor.Infrastructure.Updates;

namespace BabyMonitor.Infrastructure.Tests.Updates;

/// <summary>
/// TTL-очистка кэша обновлений: устаревший APK с именем текущего манифеста (например,
/// оставленный после UnknownSourcesRequired) удаляется при старте загрузки и скачивается заново.
/// </summary>
public sealed class UpdateCacheTtlTests
{
    [Fact]
    public async Task I09_устаревший_валидный_apk_текущего_манифеста_удаляется_по_TTL_и_перекачивается()
    {
        var now = new DateTimeOffset(2026, 11, 8, 12, 0, 0, TimeSpan.Zero);
        var apkBytes = UpdateTestData.CreateApkBytes(2048);
        var manifest = UpdateTestData.CreateManifest(apkBytes);
        var handler = new FakeHttpMessageHandler((_, _) => Task.FromResult(UpdateTestData.BytesResponse(apkBytes)));
        using var httpClient = new HttpClient(handler);
        using var cache = new TempCacheDirectory();
        var finalPath = Path.Combine(cache.Path, manifest.ApkAssetName);
        await File.WriteAllBytesAsync(finalPath, apkBytes);
        File.SetLastWriteTimeUtc(finalPath, now.UtcDateTime.AddHours(-48));
        var downloader = new ApkUpdateDownloader(httpClient, cache.Path, new FixedUpdatesTimeProvider(now));

        var result = await downloader.DownloadAsync(manifest, null, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error?.Code);
        Assert.Equal(1, handler.CallCount);
        Assert.Equal(apkBytes, await File.ReadAllBytesAsync(finalPath));
    }

    [Fact]
    public async Task I09_публичная_TTL_очистка_удаляет_устаревшие_apk_без_загрузки()
    {
        var now = new DateTimeOffset(2026, 11, 8, 12, 0, 0, TimeSpan.Zero);
        using var cache = new TempCacheDirectory();
        var oldFinal = Path.Combine(cache.Path, "BabyMonitor-0.4.0.apk");
        var freshFinal = Path.Combine(cache.Path, "BabyMonitor-0.5.0.apk");
        var oldTemp = Path.Combine(cache.Path, "babymonitor-update-old.apk.tmp");
        var freshTemp = Path.Combine(cache.Path, "babymonitor-update-fresh.apk.tmp");
        var unrelated = Path.Combine(cache.Path, "notes.txt");
        await File.WriteAllBytesAsync(oldFinal, [1]);
        await File.WriteAllBytesAsync(freshFinal, [2]);
        await File.WriteAllBytesAsync(oldTemp, [3]);
        await File.WriteAllBytesAsync(freshTemp, [4]);
        await File.WriteAllBytesAsync(unrelated, [5]);
        File.SetLastWriteTimeUtc(oldFinal, now.UtcDateTime.AddHours(-48));
        File.SetLastWriteTimeUtc(freshFinal, now.UtcDateTime.AddHours(-1));
        File.SetLastWriteTimeUtc(oldTemp, now.UtcDateTime.AddHours(-48));
        File.SetLastWriteTimeUtc(freshTemp, now.UtcDateTime.AddHours(-1));
        File.SetLastWriteTimeUtc(unrelated, now.UtcDateTime.AddHours(-48));

        var deleted = UpdateCacheMaintenance.CleanupStaleApks(
            cache.Path,
            new FixedUpdatesTimeProvider(now));

        Assert.Equal(2, deleted);
        Assert.False(File.Exists(oldFinal));
        Assert.False(File.Exists(oldTemp));
        Assert.True(File.Exists(freshFinal));
        Assert.True(File.Exists(freshTemp));
        Assert.True(File.Exists(unrelated), "Очистка не должна трогать посторонние файлы кэша.");
    }
}
