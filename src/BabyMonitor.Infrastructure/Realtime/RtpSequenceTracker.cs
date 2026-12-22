namespace BabyMonitor.Infrastructure.Realtime;

/// <summary>
/// Отслеживает 16-битную нумерацию RTP-пакетов media-потока и вычисляет число потерянных кадров
/// перед текущим. Нужен для in-band FEC: при разрыве последовательности координатор сначала
/// восстанавливает предыдущий кадр из текущего. Дубликаты и старые/переупорядоченные пакеты
/// в окне <see cref="MaxLostFrames"/> не считаются потерей и не сдвигают базу; большой скачок
/// вперёд (в том числе через половину пространства нумерации) сбрасывает базу на текущий номер.
/// Не потокобезопасен: вызывается из единственного обработчика RTP-пакетов transport-адаптера.
/// </summary>
public sealed class RtpSequenceTracker
{
    /// <summary>Максимальное число потерянных кадров, которое передаётся в FEC-декод.</summary>
    public const int MaxLostFrames = 8;

    private const int HalfSequenceSpace = 0x8000;
    private const int SequenceSpace = 0x10000;

    private bool _hasBase;
    private ushort _lastSequenceNumber;

    /// <summary>
    /// Учитывает очередной номер последовательности RTP и возвращает число потерянных кадров
    /// перед ним (1..<see cref="MaxLostFrames"/>). Первый вызов, последовательный кадр, дубликат,
    /// старый/переупорядоченный пакет в окне <see cref="MaxLostFrames"/> или скачок больше
    /// <see cref="MaxLostFrames"/> дают 0; большой скачок вперёд сбрасывает базу на текущий номер,
    /// а старый пакет в окне reorder базу не меняет.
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
        if (delta == 0)
        {
            return 0;
        }

        if (delta > HalfSequenceSpace)
        {
            var reverseDistance = SequenceSpace - delta;
            if (reverseDistance <= MaxLostFrames)
            {
                // Пакет пришёл из прошлого (reorder/дубликат через 2^16): база остаётся на максимуме,
                // иначе потеряется уже учтённый прогресс нумерации.
                return 0;
            }

            // Большой скачок вперёд через половину пространства нумерации: сбрасываем базу на
            // текущий номер, чтобы следующие кадры считались от новой базы.
            _lastSequenceNumber = sequenceNumber;
            return 0;
        }

        if (delta == 1)
        {
            _lastSequenceNumber = sequenceNumber;
            return 0;
        }

        _lastSequenceNumber = sequenceNumber;
        var lostFrames = delta - 1;
        return lostFrames > MaxLostFrames ? 0 : lostFrames;
    }
}
