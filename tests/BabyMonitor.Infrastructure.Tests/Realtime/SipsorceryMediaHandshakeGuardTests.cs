using System.Text.RegularExpressions;

namespace BabyMonitor.Infrastructure.Tests.Realtime;

/// <summary>
/// Guard-тест SipsorceryMediaHandshake: все асинхронные шаги media-handshake, включая
/// setLocalDescription, ограничены общим mediaToken/таймаутом MediaConnectTimeout.
/// </summary>
public sealed class SipsorceryMediaHandshakeGuardTests
{
    [Fact]
    public void SetLocalDescription_ограничен_токеном_media_handshake()
    {
        var source = ReadSource("src/BabyMonitor.Infrastructure/Realtime/SipsorceryMediaHandshake.cs");

        Assert.True(
            Regex.IsMatch(
                source,
                @"setLocalDescription\s*\([^;]*?\)\s*\.WaitAsync\s*\(\s*cancellationToken\s*\)",
                RegexOptions.Singleline | RegexOptions.CultureInvariant),
            "setLocalDescription обязан быть ограничен mediaToken/token-ом через WaitAsync(cancellationToken).");
    }

    private static string ReadSource(string relativePath)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "BabyMonitor.slnx")))
            {
                return File.ReadAllText(Path.Combine(directory.FullName, relativePath));
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Корень репозитория с BabyMonitor.slnx не найден.");
    }
}
