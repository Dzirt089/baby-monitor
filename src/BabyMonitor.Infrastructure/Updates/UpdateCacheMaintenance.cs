namespace BabyMonitor.Infrastructure.Updates;

/// <summary>
/// Публичная TTL-очистка кэша обновлений: удаляет устаревшие APK и временные файлы загрузки
/// старше <paramref name="staleAge"/> (по умолчанию 24 часа). Может вызываться при старте
/// приложения/composition root-ом без запуска новой загрузки.
/// </summary>
public static class UpdateCacheMaintenance
{
    private const string TempFileSuffix = ".apk.tmp";
    private const string ApkFileSuffix = ".apk";

    private static readonly TimeSpan DefaultStaleAge = TimeSpan.FromHours(24);

    /// <summary>
    /// Удаляет устаревшие update-APK и temp-файлы из каталога кэша. Отсутствующий каталог — no-op.
    /// </summary>
    /// <param name="cacheDirectory">Каталог внутреннего кэша обновлений.</param>
    /// <param name="timeProvider">Источник времени; по умолчанию <see cref="TimeProvider.System"/>.</param>
    /// <param name="staleAge">Возраст, после которого файл считается устаревшим; больше нуля.</param>
    /// <returns>Количество удалённых файлов.</returns>
    /// <exception cref="ArgumentException">Каталог пуст или некорректен.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="staleAge"/> не положителен.</exception>
    public static int CleanupStaleApks(
        string cacheDirectory,
        TimeProvider? timeProvider = null,
        TimeSpan? staleAge = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheDirectory);
        var age = staleAge ?? DefaultStaleAge;
        if (age <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(staleAge), age, "Срок устаревания файлов кэша должен быть больше нуля.");
        }

        var fullPath = Path.GetFullPath(cacheDirectory);
        if (!Directory.Exists(fullPath))
        {
            return 0;
        }

        var cutoffUtc = ((timeProvider ?? TimeProvider.System).GetUtcNow() - age).UtcDateTime;
        var deleted = 0;
        try
        {
            foreach (var path in Directory.EnumerateFiles(fullPath))
            {
                var isTemp = path.EndsWith(TempFileSuffix, StringComparison.OrdinalIgnoreCase);
                var isFinal = !isTemp && path.EndsWith(ApkFileSuffix, StringComparison.OrdinalIgnoreCase);
                if (!isTemp && !isFinal)
                {
                    continue;
                }

                try
                {
                    if (File.GetLastWriteTimeUtc(path) < cutoffUtc)
                    {
                        File.Delete(path);
                        deleted++;
                    }
                }
                catch (IOException)
                {
                    // Файл занят параллельной загрузкой/удалён конкурентно: очистка best-effort.
                }
                catch (UnauthorizedAccessException)
                {
                    // Нет прав на удаление отдельного файла: очистка best-effort.
                }
            }
        }
        catch (IOException)
        {
            // Каталог кэша недоступен для перечисления: очистка best-effort.
        }
        catch (UnauthorizedAccessException)
        {
            // Нет прав на перечисление: очистка best-effort.
        }

        return deleted;
    }
}
