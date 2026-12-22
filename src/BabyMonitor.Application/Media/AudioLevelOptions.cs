namespace BabyMonitor.Application.Media;

/// <summary>
/// Пороги детектора громкости звука ребёнка. Значения — измеряемые настройки, не скрытые:
/// порог входа выше порога выхода даёт гистерезис, attack/hold не дают одиночному щелчку
/// приглушать музыку, autoCalibrate поднимает порог под фоновый шум (D13).
/// </summary>
public sealed record AudioLevelOptions
{
    /// <summary>Порог «громко», dBFS. По умолчанию −30 dBFS (плач/крик).</summary>
    public const double DefaultLoudThresholdDb = -30d;

    /// <summary>Порог «тихо», dBFS. По умолчанию −38 dBFS.</summary>
    public const double DefaultQuietThresholdDb = -38d;

    /// <summary>
    /// Сколько кадров подряд должны быть громкими (RMS окна), чтобы включить attention.
    /// По D4 — 10 кадров 20 мс = 200 мс (было 3 кадра = 60 мс).
    /// </summary>
    public const int DefaultAttackFrames = 10;

    /// <summary>Сколько кадров удерживать attention после последнего громкого кадра (20 мс/кадр).</summary>
    public const int DefaultHoldFrames = 75;

    /// <summary>Маржа над фоновым шумом, дБ: минимальное превышение фона для «громко».</summary>
    public const double DefaultNoiseFloorMarginDb = 12d;

    /// <summary>Нижняя граница оценки фонового шума, dBFS.</summary>
    public const double MinNoiseFloorDb = -60d;

    /// <summary>Верхняя граница оценки фонового шума, dBFS.</summary>
    public const double MaxNoiseFloorDb = -20d;

    /// <summary>Минимально допустимая маржа над фоном, дБ.</summary>
    public const double MinNoiseFloorMarginDb = 3d;

    /// <summary>Максимально допустимая маржа над фоном, дБ.</summary>
    public const double MaxNoiseFloorMarginDb = 30d;

    /// <summary>Создаёт настройки детектора.</summary>
    /// <param name="loudThresholdDb">Порог входа, dBFS.</param>
    /// <param name="quietThresholdDb">Порог выхода, dBFS; должен быть ниже порога входа.</param>
    /// <param name="attackFrames">Число громких кадров подряд для включения.</param>
    /// <param name="holdFrames">Число кадров удержания после громкого звука.</param>
    /// <param name="autoCalibrate">
    /// Подстраивать порог входа под фоновый шум: эффективный порог =
    /// max(<paramref name="loudThresholdDb"/>, фон + <paramref name="noiseFloorMarginDb"/> +
    /// (<paramref name="loudThresholdDb"/> − <see cref="DefaultLoudThresholdDb"/>)).
    /// </param>
    /// <param name="noiseFloorMarginDb">Маржа над фоновым шумом, дБ; допустимо 3..30.</param>
    /// <exception cref="ArgumentOutOfRangeException">Пороги, длительности или маржа некорректны.</exception>
    public AudioLevelOptions(
        double loudThresholdDb = DefaultLoudThresholdDb,
        double quietThresholdDb = DefaultQuietThresholdDb,
        int attackFrames = DefaultAttackFrames,
        int holdFrames = DefaultHoldFrames,
        bool autoCalibrate = false,
        double noiseFloorMarginDb = DefaultNoiseFloorMarginDb)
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

        if (!double.IsFinite(noiseFloorMarginDb)
            || noiseFloorMarginDb < MinNoiseFloorMarginDb
            || noiseFloorMarginDb > MaxNoiseFloorMarginDb)
        {
            throw new ArgumentOutOfRangeException(
                nameof(noiseFloorMarginDb),
                noiseFloorMarginDb,
                "Маржа над фоновым шумом должна быть конечной в диапазоне 3..30 дБ.");
        }

        LoudThresholdDb = loudThresholdDb;
        QuietThresholdDb = quietThresholdDb;
        AttackFrames = attackFrames;
        HoldFrames = holdFrames;
        AutoCalibrate = autoCalibrate;
        NoiseFloorMarginDb = noiseFloorMarginDb;
    }

    /// <summary>Порог входа, dBFS.</summary>
    public double LoudThresholdDb { get; }

    /// <summary>Порог выхода, dBFS.</summary>
    public double QuietThresholdDb { get; }

    /// <summary>Число громких кадров подряд для включения.</summary>
    public int AttackFrames { get; }

    /// <summary>Число кадров удержания после последнего громкого кадра.</summary>
    public int HoldFrames { get; }

    /// <summary>Подстраивать ли порог входа под фоновый шум.</summary>
    public bool AutoCalibrate { get; }

    /// <summary>Маржа над фоновым шумом, дБ.</summary>
    public double NoiseFloorMarginDb { get; }
}
