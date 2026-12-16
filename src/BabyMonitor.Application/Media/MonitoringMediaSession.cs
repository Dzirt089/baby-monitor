namespace BabyMonitor.Application.Media;

/// <summary>
/// Композиция одного media-сеанса: координатор и его зависимости, которыми владеет composition root
/// и которые должны быть освобождены вместе с сеансом. Presentation/FGS работают через
/// <see cref="Coordinator"/>; освобождение — только через <see cref="DisposeAsync"/>.
/// </summary>
public sealed class MonitoringMediaSession : IAsyncDisposable
{
    private readonly IDisposable? _ownedCodec;
    private readonly IAsyncDisposable? _ownedDependency;
    private readonly Action<Exception>? _cleanupFailureObserver;
    private int _disposed;

    /// <summary>Создаёт обёртку сеанса.</summary>
    /// <param name="coordinator">Координатор media-сеанса (владеет transport/listener/audio/discovery).</param>
    /// <param name="ownedCodec">
    /// Кодек сеанса (IDisposable), созданный composition root-ом; освобождается этим объектом.
    /// Может быть null.
    /// </param>
    /// <param name="ownedDependency">
    /// Дополнительная зависимость, которой владеет composition root (например, IConnectivityMonitor);
    /// освобождается этим объектом. Может быть null.
    /// </param>
    /// <param name="cleanupFailureObserver">
    /// Необязательный наблюдатель ошибок best-effort освобождения кодека/внешней зависимости.
    /// Вызывается с исключением без изменения исхода DisposeAsync; composition root передаёт
    /// безопасный лог типа исключения. null — ошибки очистки не наблюдаются (поведение best-effort).
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="coordinator"/> равен null.</exception>
    public MonitoringMediaSession(
        MonitoringMediaCoordinator coordinator,
        IDisposable? ownedCodec,
        IAsyncDisposable? ownedDependency,
        Action<Exception>? cleanupFailureObserver = null)
    {
        ArgumentNullException.ThrowIfNull(coordinator);
        Coordinator = coordinator;
        _ownedCodec = ownedCodec;
        _ownedDependency = ownedDependency;
        _cleanupFailureObserver = cleanupFailureObserver;
    }

    /// <summary>Координатор media-сеанса.</summary>
    public MonitoringMediaCoordinator Coordinator { get; }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        // Порядок: координатор (циклы/сессии) → кодек → внешняя зависимость; сбой любого шага
        // не должен блокировать освобождение остальных (Application без logging).
        try
        {
            await Coordinator.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            try
            {
                _ownedCodec?.Dispose();
            }
            catch (Exception exception)
            {
                // Best effort: освобождение остальных шагов важнее ошибки одного Dispose;
                // наблюдатель получает исключение для безопасного лога типа.
                NotifyCleanupFailure(exception);
            }

            if (_ownedDependency is not null)
            {
                try
                {
                    await _ownedDependency.DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    // Освобождение зависимости не должно подменять исход сеанса (Application без logging).
                    NotifyCleanupFailure(exception);
                }
            }
        }
    }

    private void NotifyCleanupFailure(Exception exception)
    {
        var observer = _cleanupFailureObserver;
        if (observer is null)
        {
            return;
        }

        try
        {
            observer(exception);
        }
        catch (Exception)
        {
            // Наблюдатель диагностики не должен ломать очистку сеанса.
        }
    }
}
