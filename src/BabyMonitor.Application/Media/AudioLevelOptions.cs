namespace BabyMonitor.Application.Media;

/// <summary>
/// Пороги детектора громкости звука ребёнка. Значения — измеряемые настройки, не скрытые:
/// порог входа выше порога выхода даёт гистерезис, attack/hold не дают одиночному щелчку
/// приглушать музыку.
/// </summary>
public sealed record AudioLevelOptions
{
    /// <summary>Порог «громко», dBFS. По умолчанию −30 dBFS (плач/крик).</summary>
    public const double DefaultLoudThresholdDb = -30d;

    /// <summary>Порог «тихо», dBFS. По умолчанию −38 dBFS.</summary>
    public const double DefaultQuietThresholdDb = -38d;

    /// <summary>Сколько кадров подряд должны быть громкими, чтобы включить attention.</summary>
    public const int DefaultAttackFrames = 3;

    /// <summary>Сколько кадров удерживать attention после последнего громкого кадра (20 мс/кадр).</summary>
    public const int DefaultHoldFrames = 75;

    /// <summary>Создаёт настройки детектора.</summary>
    /// <param name="loudThresholdDb">Порог входа, dBFS.</param>
    /// <param name="quietThresholdDb">Порог выхода, dBFS; должен быть ниже порога входа.</param>
    /// <param name="attackFrames">Число громких кадров подряд для включения.</param>
    /// <param name="holdFrames">Число кадров удержания после громкого звука.</param>
    /// <exception cref="ArgumentOutOfRangeException">Пороги или длительности некорректны.</exception>
    public AudioLevelOptions(
        double loudThresholdDb = DefaultLoudThresholdDb,
        double quietThresholdDb = DefaultQuietThresholdDb,
        int attackFrames = DefaultAttackFrames,
        int holdFrames = DefaultHoldFrames)
    {
        if (!double.IsFinite(loudThresholdDb) || loudThresholdDb > 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(loudThresholdDb),
                loudThresholdDb,
                "Порог громкости должен быть конечным и не выше 0 dBFS.");
        }

        if (!double.IsFinite(quietThresholdDb) || quietThresholdDb >= loudThresholdDb)
        {
            throw new ArgumentOutOfRangeException(
                nameof(quietThresholdDb),
                quietThresholdDb,
                "Порог тишины должен быть конечным и ниже порога громкости.");
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(attackFrames);
        ArgumentOutOfRangeException.ThrowIfNegative(holdFrames);

        LoudThresholdDb = loudThresholdDb;
        QuietThresholdDb = quietThresholdDb;
        AttackFrames = attackFrames;
        HoldFrames = holdFrames;
    }

    /// <summary>Порог входа, dBFS.</summary>
    public double LoudThresholdDb { get; }

    /// <summary>Порог выхода, dBFS.</summary>
    public double QuietThresholdDb { get; }

    /// <summary>Число громких кадров подряд для включения.</summary>
    public int AttackFrames { get; }

    /// <summary>Число кадров удержания после последнего громкого кадра.</summary>
    public int HoldFrames { get; }
}
