using BabyMonitor.Application.Results;

namespace BabyMonitor.Application.Tests.Results;

/// <summary>Контракт форматирования ошибки: основной UI получает только человеческий текст, диагностика — код и текст.</summary>
public sealed class UserErrorFormatterTests
{
    [Fact]
    public void Для_пользователя_сообщение_возвращается_без_кода()
    {
        var text = UserErrorFormatter.ForUser("pairing.invalid_qr", "QR повреждён", "Что-то пошло не так.");

        Assert.Equal("QR повреждён", text);
        Assert.DoesNotContain("pairing.invalid_qr", text);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("   ")]
    [InlineData("\t")]
    public void Для_пользователя_пустое_или_пробельное_сообщение_заменяется_fallback(string message)
    {
        var text = UserErrorFormatter.ForUser("pairing.invalid_qr", message, "Не удалось подключиться.");

        Assert.Equal("Не удалось подключиться.", text);
    }

    [Fact]
    public void Для_пользователя_null_сообщение_заменяется_fallback()
    {
        var text = UserErrorFormatter.ForUser("pairing.invalid_qr", null, "Не удалось подключиться.");

        Assert.Equal("Не удалось подключиться.", text);
    }

    [Fact]
    public void Для_диагностики_код_и_сообщение_склеиваются_через_двоеточие()
    {
        var text = UserErrorFormatter.ForDiagnostics("pairing.invalid_qr", "QR повреждён", "Ошибка.");

        Assert.Equal("pairing.invalid_qr: QR повреждён", text);
    }

    [Fact]
    public void Для_диагностики_пустой_код_даёт_только_сообщение()
    {
        var text = UserErrorFormatter.ForDiagnostics("", "QR повреждён", "Ошибка.");

        Assert.Equal("QR повреждён", text);
        Assert.DoesNotContain(":", text);
    }

    [Fact]
    public void Для_диагностики_пустое_сообщение_заменяется_fallback()
    {
        var text = UserErrorFormatter.ForDiagnostics("pairing.invalid_qr", "", "Ошибка.");

        Assert.Equal("pairing.invalid_qr: Ошибка.", text);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Для_пользователя_null_или_пустой_код_даёт_только_сообщение_без_двоеточия(string? code)
    {
        var text = UserErrorFormatter.ForUser(code, "QR повреждён", "Что-то пошло не так.");

        Assert.Equal("QR повреждён", text);
        Assert.DoesNotContain(":", text);
    }

    [Fact]
    public void Для_диагностики_null_код_даёт_только_сообщение()
    {
        var text = UserErrorFormatter.ForDiagnostics(null, "QR повреждён", "Ошибка.");

        Assert.Equal("QR повреждён", text);
        Assert.DoesNotContain(":", text);
    }

    [Fact]
    public void Для_пользователя_сообщение_с_двоеточием_не_обрезается()
    {
        var text = UserErrorFormatter.ForUser("pairing.invalid_qr", "Ошибка: подробности", "Что-то пошло не так.");

        Assert.Equal("Ошибка: подробности", text);
    }

    [Fact]
    public void Для_пользователя_null_fallback_бросает_ArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => UserErrorFormatter.ForUser("code", "сообщение", null!));
        Assert.Throws<ArgumentNullException>(() => UserErrorFormatter.ForUser(null, null, null!));
    }

    [Fact]
    public void Для_пользователя_пробельный_fallback_возвращается_как_есть()
    {
        // Контракт проверяет только null fallback; пробельный fallback возвращается без подмены.
        var text = UserErrorFormatter.ForUser("pairing.invalid_qr", "   ", "   ");

        Assert.Equal("   ", text);
    }

    [Fact]
    public void Для_диагностики_null_fallback_бросает_ArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => UserErrorFormatter.ForDiagnostics("code", "сообщение", null!));
        Assert.Throws<ArgumentNullException>(() => UserErrorFormatter.ForDiagnostics(null, null, null!));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t")]
    public void Для_диагностики_пробельный_код_игнорируется_и_даёт_только_сообщение(string code)
    {
        var text = UserErrorFormatter.ForDiagnostics(code, "QR повреждён", "Ошибка.");

        Assert.Equal("QR повреждён", text);
        Assert.DoesNotContain(":", text);
    }

    [Theory]
    [InlineData(" ")]
    [InlineData("   ")]
    [InlineData("\t")]
    public void Для_диагностики_пробельное_сообщение_заменяется_fallback(string message)
    {
        var text = UserErrorFormatter.ForDiagnostics("pairing.invalid_qr", message, "Ошибка.");

        Assert.Equal("pairing.invalid_qr: Ошибка.", text);
    }

    [Fact]
    public void Для_диагностики_null_код_и_null_сообщение_дают_только_fallback()
    {
        var text = UserErrorFormatter.ForDiagnostics(null, null, "Ошибка.");

        Assert.Equal("Ошибка.", text);
        Assert.DoesNotContain(":", text);
    }

    [Fact]
    public void Для_диагностики_пустой_код_и_пустое_сообщение_дают_fallback()
    {
        var text = UserErrorFormatter.ForDiagnostics("", "", "Ошибка.");

        Assert.Equal("Ошибка.", text);
        Assert.DoesNotContain(":", text);
    }

    [Fact]
    public void Для_диагностики_пробельные_код_и_сообщение_дают_fallback()
    {
        var text = UserErrorFormatter.ForDiagnostics("  ", "  ", "Ошибка.");

        Assert.Equal("Ошибка.", text);
        Assert.DoesNotContain(":", text);
    }

    [Fact]
    public void Для_диагностики_пустое_сообщение_с_пробельным_кодом_даёт_только_fallback()
    {
        var text = UserErrorFormatter.ForDiagnostics(" ", "", "Ошибка.");

        Assert.Equal("Ошибка.", text);
        Assert.DoesNotContain(":", text);
    }

    [Fact]
    public void Для_пользователя_null_сообщение_и_null_код_дают_fallback()
    {
        var text = UserErrorFormatter.ForUser(null, null, "Что-то пошло не так.");

        Assert.Equal("Что-то пошло не так.", text);
    }
}
