using Android.Content;
using AndroidResources = Android.Content.Res.Resources;

namespace BabyMonitor.Platform.Android.Resources;

/// <summary>
/// Резолв строковых ресурсов Android по имени (snake_case из <c>ForegroundStringKeys</c> и
/// <c>PlatformStringKeys</c>). Нужен слою Platform.Android, который не ссылается на App и потому
/// не может обращаться к сгенерированным <c>Resource.String.*</c>; имена ресурсов лежат в
/// Application-константах, а значения — в <c>src/BabyMonitor.App/Resources/values/strings.xml</c>.
/// Резолв идёт через <see cref="AndroidResources.GetIdentifier(string, string?, string?)"/>.
/// </summary>
public static class AndroidStringResources
{
    /// <summary>Тип ресурса Android для строк.</summary>
    private const string StringResourceType = "string";

    /// <summary>
    /// Возвращает строку ресурса по имени; при отсутствии ресурса (или пустом значении)
    /// возвращает <paramref name="fallback"/>, не бросая исключений — сервис не должен падать
    /// из-за отсутствующего ресурса.
    /// </summary>
    /// <param name="context">Android context приложения (сервис или host-адаптер).</param>
    /// <param name="name">Имя строкового ресурса (snake_case, из <c>ForegroundStringKeys</c> или <c>PlatformStringKeys</c>).</param>
    /// <param name="fallback">Значение на случай отсутствия ресурса.</param>
    /// <returns>Локализованная строка либо <paramref name="fallback"/>.</returns>
    public static string Get(Context context, string name, string fallback)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(fallback);

        if (TryResolve(context, name, out var value))
        {
            return value;
        }

        return fallback;
    }

    /// <summary>
    /// Возвращает строку ресурса по имени; при отсутствии ресурса кидает
    /// <see cref="InvalidOperationException"/> — чтобы missing-ключ ловился и в runtime, и в
    /// guard-тесте, а не тихо подменялся заглушкой.
    /// </summary>
    /// <param name="context">Android context приложения.</param>
    /// <param name="name">Имя строкового ресурса (snake_case, из <c>ForegroundStringKeys</c> или <c>PlatformStringKeys</c>).</param>
    /// <returns>Локализованная строка из ресурсов.</returns>
    /// <exception cref="InvalidOperationException">Ресурс с указанным именем не найден.</exception>
    public static string GetRequired(Context context, string name)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(name);

        if (TryResolve(context, name, out var value))
        {
            return value;
        }

        throw new InvalidOperationException(
            $"Строковый ресурс '{name}' не найден в strings.xml (package '{context.PackageName}').");
    }

    private static bool TryResolve(Context context, string name, out string value)
    {
        value = string.Empty;

        var resources = context.Resources;
        var packageName = context.PackageName;
        if (resources is null || string.IsNullOrWhiteSpace(packageName))
        {
            return false;
        }

        var id = resources.GetIdentifier(name, StringResourceType, packageName);
        if (id == 0)
        {
            return false;
        }

        try
        {
            var resolved = resources.GetString(id);
            if (string.IsNullOrWhiteSpace(resolved))
            {
                return false;
            }

            value = resolved;
            return true;
        }
        catch (AndroidResources.NotFoundException)
        {
            return false;
        }
    }
}
