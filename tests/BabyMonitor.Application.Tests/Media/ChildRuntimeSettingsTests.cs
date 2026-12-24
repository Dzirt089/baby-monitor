using BabyMonitor.Application.Media;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// Версионное ожидание Child-настроек: ожидание с известной версией завершается сразу, если
/// обновление уже произошло (иначе media-цикл пропускал бы Settings, пришедший между Apply и
/// регистрацией ожидания — гонка M16), и ждёт следующего обновления, если версия актуальна.
/// </summary>
public sealed class ChildRuntimeSettingsTests
{
    [Fact]
    public async Task Ожидание_с_известной_версией_завершается_сразу_если_обновление_уже_было()
    {
        var settings = new ChildRuntimeSettings();
        var knownVersion = settings.Version;
        var updated = new AudioDetectionSettingsSnapshot(
            AudioSensitivityPreset.VeryHigh,
            autoCalibrate: false,
            cryAiEnabled: true);

        settings.Update(updated);
        var waitTask = settings.WaitForChangeAsync(knownVersion, CancellationToken.None);

        Assert.True(waitTask.IsCompleted, "Ожидание уже наступившего изменения не должно блокироваться.");
        await waitTask;
    }

    [Fact]
    public async Task Ожидание_с_известной_версией_ждёт_будущего_обновления()
    {
        var settings = new ChildRuntimeSettings();
        var knownVersion = settings.Version;
        var waitTask = settings.WaitForChangeAsync(knownVersion, CancellationToken.None);

        Assert.False(waitTask.IsCompleted, "Ожидание будущего изменения не должно завершаться сразу.");

        settings.Update(new AudioDetectionSettingsSnapshot(
            AudioSensitivityPreset.High,
            autoCalibrate: false,
            cryAiEnabled: false));

        await waitTask.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Ожидание_после_применения_текущей_версии_ждёт_следующего_обновления()
    {
        var settings = new ChildRuntimeSettings();
        settings.Update(new AudioDetectionSettingsSnapshot(
            AudioSensitivityPreset.Normal,
            autoCalibrate: false,
            cryAiEnabled: true));
        var knownVersion = settings.Version;

        var waitTask = settings.WaitForChangeAsync(knownVersion, CancellationToken.None);
        Assert.False(waitTask.IsCompleted);

        settings.Update(new AudioDetectionSettingsSnapshot(
            AudioSensitivityPreset.Low,
            autoCalibrate: false,
            cryAiEnabled: true));

        await waitTask.WaitAsync(TimeSpan.FromSeconds(5));
    }
}
