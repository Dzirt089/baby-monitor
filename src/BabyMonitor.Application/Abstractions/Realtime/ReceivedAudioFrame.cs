namespace BabyMonitor.Application.Abstractions.Realtime;

/// <summary>
/// Принятый закодированный аудиокадр (Opus payload). Кодек и его профиль — ответственность
/// transport-адаптера; Domain и Application не интерпретируют байты аудио.
/// </summary>
/// <remarks>
/// Владение буфером: <see cref="Payload"/> действителен только до следующего шага перечисления
/// <see cref="IRealtimeTransportSession.ReceiveAudioAsync"/>. Адаптер обязан не переиспользовать
/// буфер до возврата управления потребителю; потребитель копирует данные, если они нужны дольше.
/// <para>
/// <c>default(ReceivedAudioFrame)</c> не является валидным кадром (пустой payload) и не должен
/// передаваться между слоями: адаптеры обязаны создавать кадры через конструктор. Отсутствие
/// кадра моделируется отсутствием элемента в потоке, а не default-значением.
/// </para>
/// </remarks>
public readonly struct ReceivedAudioFrame
{
    /// <summary>Максимальное число потерянных кадров перед текущим, передаваемое в FEC-декод.</summary>
    public const int MaxLostFramesBefore = 8;

    /// <summary>Создаёт ссылку на принятый кадр.</summary>
    /// <param name="payload">Закодированный Opus-кадр непустой длины.</param>
    /// <param name="lostFramesBefore">
    /// Число потерянных RTP-кадров перед текущим (0..<see cref="MaxLostFramesBefore"/>) по разрыву
    /// нумерации последовательности; &gt; 0 разрешает FEC-восстановление предыдущего кадра.
    /// </param>
    /// <exception cref="ArgumentException">Кадр пуст.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="lostFramesBefore"/> вне диапазона 0..<see cref="MaxLostFramesBefore"/>.
    /// </exception>
    public ReceivedAudioFrame(ReadOnlyMemory<byte> payload, int lostFramesBefore = 0)
    {
        if (payload.IsEmpty)
        {
            throw new ArgumentException("Принятый аудиокадр не может быть пустым.", nameof(payload));
        }

        if (lostFramesBefore is < 0 or > MaxLostFramesBefore)
        {
            throw new ArgumentOutOfRangeException(
                nameof(lostFramesBefore),
                lostFramesBefore,
                "Число потерянных кадров перед текущим должно быть в диапазоне 0..8.");
        }

        Payload = payload;
        LostFramesBefore = lostFramesBefore;
    }

    /// <summary>Закодированный аудиокадр; валиден в рамках шага перечисления.</summary>
    public ReadOnlyMemory<byte> Payload { get; }

    /// <summary>Число потерянных RTP-кадров перед текущим (0 — потерь не было).</summary>
    public int LostFramesBefore { get; }
}
