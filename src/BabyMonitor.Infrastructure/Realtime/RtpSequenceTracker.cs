namespace BabyMonitor.Infrastructure.Realtime;

/// <summary>
/// Отслеживает 16-битную нумерацию RTP-пакетов media-потока и вычисляет число потерянных кадров
/// перед текущим. Нужен для in-band FEC: при разрыве последовательности координатор сначала
/// восстанавливает предыдущий кадр из текущего. Дубликаты, старые номера и слишком большие скачки
/// не считаются потерей и сбрасывают базу на текущий номер. Не потокобезопасен: вызывается из
/// единственного обработчика RTP-пакетов transport-адаптера.
/// </summary>
public sealed class RtpSequenceTracker
{
    /// <summary>Максимальное число потерянных кадров, которое передаётся в FEC-декод.</summary>
    public const int MaxLostFrames = 8;

    private bool _hasBase;
    private ushort _lastSequenceNumber;

    /// <summary>
    /// Учитывает очередной номер последовательности RTP и возвращает число потерянных кадров
    /// перед ним (1..<see cref="MaxLostFrames"/>). Первый вызов, последовательный кадр, дубликат,
    /// старый номер или скачок больше <see cref="MaxLostFrames"/> дают 0; база при этом сбрасывается
    /// на текущий номер.
    /// </summary>
    /// <param name="sequenceNumber">16-битный номер последовательности RTP-пакета.</param>
    /// <returns>Число потерянных кадров перед текущим (0 — потерь нет или разрыв не учитывается).</returns>
    public int Observe(ushort sequenceNumber)
    {
        if (!_hasBase)
        {
            _hasBase = true;
            _lastSequenceNumber = sequenceNumber;
            return 0;
        }

        // Разность по модулю 2^16: переполнение номера последовательности не ломает расчёт.
        var delta = (ushort)(sequenceNumber - _lastSequenceNumber);
        _lastSequenceNumber = sequenceNumber;

        if (delta <= 1)
        {
            // delta == 0 — дубликат, delta == 1 — последовательный кадр.
            return 0;
        }

        var lostFrames = delta - 1;
        return lostFrames > MaxLostFrames ? 0 : lostFrames;
    }
}
