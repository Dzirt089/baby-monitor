namespace BabyMonitor.Application.Results;

/// <summary>
/// Единая точка, где решается, что пользователь увидит в основном UI и что попадёт в диагностику.
/// Код ошибки полезен поддержке, но ничего не говорит человеку: в основном интерфейсе он только
/// пугает, поэтому наружу отдаётся лишь понятное сообщение. Пустое сообщение модели означает,
/// что показать нечего — тогда выводится общий текст экрана.
/// </summary>
public static class UserErrorFormatter
{
    /// <summary>
    /// Текст ошибки для пользователя: только человеческое сообщение, без технического кода.
    /// </summary>
    /// <param name="code">Код ошибки; в результат не попадает и может быть <see langword="null"/>.</param>
    /// <param name="message">Пользовательское сообщение; пустое или пробельное заменяется fallback.</param>
    /// <param name="fallback">Общее понятное сообщение экрана при отсутствии текста.</param>
    /// <returns>Сообщение для основного UI.</returns>
    /// <exception cref="ArgumentNullException">Fallback равен <see langword="null"/>.</exception>
    public static string ForUser(string? code, string? message, string fallback)
    {
        ArgumentNullException.ThrowIfNull(fallback);

        return string.IsNullOrWhiteSpace(message) ? fallback : message;
    }

    /// <summary>
    /// Текст ошибки для экрана диагностики: код и сообщение, разделённые двоеточием.
    /// Без кода остаётся только сообщение, без сообщения — fallback, чтобы строка не оборвалась
    /// на «код:».
    /// </summary>
    /// <param name="code">Код ошибки; пустой или пробельный игнорируется.</param>
    /// <param name="message">Пользовательское сообщение; пустое или пробельное заменяется fallback.</param>
    /// <param name="fallback">Общее понятное сообщение экрана при отсутствии текста.</param>
    /// <returns>Строка диагностики.</returns>
    /// <exception cref="ArgumentNullException">Fallback равен <see langword="null"/>.</exception>
    public static string ForDiagnostics(string? code, string? message, string fallback)
    {
        ArgumentNullException.ThrowIfNull(fallback);

        var text = string.IsNullOrWhiteSpace(message) ? fallback : message;
        return string.IsNullOrWhiteSpace(code) ? text : code + ": " + text;
    }
}
