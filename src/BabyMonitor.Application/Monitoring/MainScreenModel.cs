using BabyMonitor.Application.Abstractions.Monitoring;
using BabyMonitor.Domain.Devices;

namespace BabyMonitor.Application.Monitoring;

/// <summary>
/// Модель главного экрана: по <see cref="IForegroundSessionHost"/> в <see cref="OnResume"/>
/// определяет, идёт ли уже мониторинг, чтобы показать баннер «Мониторинг идёт · Открыть» и не
/// заставлять заново выбирать роль (F20). Строки/UI-ресурсы остаются в Presentation; здесь только
/// состояние.
/// </summary>
public sealed class MainScreenModel : IDisposable
{
    private readonly IForegroundSessionHost _host;
    private bool _disposed;

    /// <summary>Создаёт модель главного экрана.</summary>
    /// <param name="host">Порт foreground-сессии.</param>
    public MainScreenModel(IForegroundSessionHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        _host = host;
    }

    /// <summary>Роль активной сессии; null, если активной сессии нет.</summary>
    public DeviceRole? ActiveRole { get; private set; }

    /// <summary>Есть ли активная (не терминальная) foreground-сессия.</summary>
    public bool HasActiveSession { get; private set; }

    /// <summary>Уведомление об изменении состояния.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Обновляет состояние по текущему снимку foreground-сессии. NotRunning — нормальное состояние,
    /// не ошибка. Терминальные снимки (Stopped/Failed) — активной сессии нет.
    /// </summary>
    /// <param name="cancellationToken">Отмена.</param>
    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        if (_disposed)
        {
            return;
        }

        var result = await _host.GetSnapshotAsync(cancellationToken);
        if (result.IsSuccess && !result.Value.IsTerminal)
        {
            ActiveRole = result.Value.Role;
            HasActiveSession = true;
        }
        else
        {
            ActiveRole = null;
            HasActiveSession = false;
        }

        RaiseChanged();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
    }

    private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);
}
