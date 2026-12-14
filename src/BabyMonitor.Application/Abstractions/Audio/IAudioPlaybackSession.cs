namespace BabyMonitor.Application.Abstractions.Audio;

/// <summary>
/// Активная сессия воспроизведения (Parent). Принимает 16-bit PCM из предоставленного вызывающим
/// буфера; реализация — Platform.Android (AudioTrack + audio focus/route). Порт не содержит
/// Android-типов.
/// </summary>
public interface IAudioPlaybackSession : IAsyncDisposable
{
    /// <summary>Формат сессии.</summary>
    AudioFormat Format { get; }

    /// <summary>
    /// Включает или выключает приоритет радионяни. При <see langword="true"/> реализация
    /// приглушает другие плееры через audio focus (may-duck) и оставляет собственный вывод
    /// слышимым; при <see langword="false"/> возвращает им нормальную громкость. Вызов
    /// идемпотентен и не блокирует media loop.
    /// </summary>
    /// <param name="active">true — звук ребёнка громкий, нужен приоритет.</param>
    void SetAttention(bool active);

    /// <summary>
    /// Записывает PCM-блок в воспроизведение. Не блокирует UI-поток; очередь ограничена, при
    /// переполнении допускается отбрасывание старых данных (latency не растёт безгранично).
    /// Runtime-отказ устройства (включая потерю audio focus) может подниматься как
    /// <see cref="System.IO.IOException"/>; вызывающий слой маппит его в типизированную ошибку
    /// (<see cref="AudioErrorCodes"/>). После StopAsync запись недопустима.
    /// </summary>
    /// <param name="pcm">PCM-данные (кратно кадру 20 мс).</param>
    /// <param name="cancellationToken">Отмена записи/остановки сессии.</param>
    /// <exception cref="OperationCanceledException">Запись отменена.</exception>
    ValueTask WriteAsync(ReadOnlyMemory<byte> pcm, CancellationToken cancellationToken);

    /// <summary>Останавливает воспроизведение; повторный вызов идемпотентен.</summary>
    /// <param name="cancellationToken">Ограничение ожидания остановки.</param>
    Task StopAsync(CancellationToken cancellationToken);
}
