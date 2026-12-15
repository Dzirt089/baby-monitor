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
}
