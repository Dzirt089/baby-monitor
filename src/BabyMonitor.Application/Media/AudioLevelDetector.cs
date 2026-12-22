using System.Buffers.Binary;

namespace BabyMonitor.Application.Media;

/// <summary>
/// Детектор громкости PCM16 mono (Parent): решает, когда звук ребёнка достаточно громкий, чтобы
/// приглушить другие плееры. Работает по кадрам 20 мс, не аллоцирует на горячем пути и не
/// содержит Android-типов.
/// </summary>
/// <remarks>
/// <para>
/// Вход в attention (D4) — по RMS-энергии окна последних <see cref="AudioLevelOptions.AttackFrames"/>
/// кадров: окно должно быть заполнено, а средний уровень окна в dBFS достигать эффективного порога
/// входа. Одиночный пик в разных кадрах не набирает энергии окна и attention не включает.
/// </para>
/// <para>
/// Выход — по гистерезису на уровне кадра: пока RMS кадра не ниже эффективного порога выхода
/// <see cref="AudioLevelOptions.QuietThresholdDb"/>, счётчик тихих кадров сбрасывается; attention
/// снимается только после <see cref="AudioLevelOptions.HoldFrames"/> кадров подряд ниже порога
/// выхода (промежуточный уровень между порогами сбрасывает счётчик).
/// </para>
/// <para>
/// При <see cref="AudioLevelOptions.AutoCalibrate"/> оценка фонового шума (<see cref="NoiseFloorDb"/>)
/// обучается по кадрам вне attention медленной EMA и поднимает эффективный порог входа:
/// max(порог пресета, фон + <see cref="AudioLevelOptions.NoiseFloorMarginDb"/> + смещение пресета
/// относительно <see cref="AudioLevelOptions.DefaultLoudThresholdDb"/>); при активном attention
/// фон не обучается. <see cref="LevelPercent"/> по-прежнему считается по пику кадра.
/// </para>
/// </remarks>
public sealed class AudioLevelDetector
{
    private const double FullScale = 32768d;

    /// <summary>Нижняя граница шкалы индикатора уровня в dBFS (тишина и −∞).</summary>
    private const double LevelFloorDb = -60d;

    /// <summary>Коэффициент EMA при росте уровня: быстрая атака, чтобы индикатор отзывался сразу.</summary>
    private const double AttackAlpha = 0.35d;

    /// <summary>Коэффициент EMA при снижении: медленный спад, чтобы индикатор не дёргался между кадрами.</summary>
    private const double ReleaseAlpha = 0.06d;

    /// <summary>Шаг EMA оценки фонового шума (D13).</summary>
    private const double NoiseFloorSmoothing = 0.02d;

    private AudioLevelOptions _options;
    private double[] _meanSquareWindow;
    private int _windowWriteIndex;
    private int _windowCount;
    private int _consecutiveQuietFrames;
    private double? _noiseFloorDb;
    private double _smoothedLevelPercent;

    /// <summary>Создаёт детектор.</summary>
    /// <param name="options">Пороги; null — значения по умолчанию.</param>
    public AudioLevelDetector(AudioLevelOptions? options = null)
    {
        _options = options ?? new AudioLevelOptions();
        _meanSquareWindow = new double[_options.AttackFrames];
    }

    /// <summary>Текущее состояние: true — звук громкий, другие плееры нужно приглушить.</summary>
    public bool IsAttentionActive { get; private set; }

    /// <summary>
    /// Сглаженный индикатор уровня звука в процентах (0..100): 0 — тишина или ниже −60 dBFS,
    /// 100 — полная шкала (0 dBFS). Считается по пику кадра независимо от attention.
    /// </summary>
    public int LevelPercent { get; private set; }

    /// <summary>
    /// Оценка фонового шума в dBFS (ограничена −60…−20 dBFS); null — фон ещё не оценивался
    /// или авто-калибровка выключена.
    /// </summary>
    public double? NoiseFloorDb => _noiseFloorDb;

    /// <summary>
    /// Применяет новые настройки на лету (смена пресета чувствительности/авто-калибровки).
    /// Текущее состояние attention и оценка фона не сбрасываются.
    /// </summary>
    /// <param name="options">Новые настройки детектора.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> равен null.</exception>
    public void UpdateOptions(AudioLevelOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (ReferenceEquals(options, _options))
        {
            return;
        }

        _options = options;
        if (_meanSquareWindow.Length != options.AttackFrames)
        {
            ResizeWindow(options.AttackFrames);
        }
    }

    /// <summary>Обрабатывает один PCM16-кадр и возвращает новое состояние attention.</summary>
    /// <param name="pcm16">PCM16 mono little-endian (кадр 20 мс).</param>
    /// <returns>true — звук громкий и удержание активно.</returns>
    public bool Process(ReadOnlySpan<byte> pcm16)
    {
        var peak = 0;
        long sumOfSquares = 0;
        var sampleCount = 0;
        for (var offset = 0; offset + sizeof(short) <= pcm16.Length; offset += sizeof(short))
        {
            var sample = BinaryPrimitives.ReadInt16LittleEndian(pcm16[offset..]);
            var magnitude = Math.Abs((int)sample);
            if (magnitude > peak)
            {
                peak = magnitude;
            }

            sumOfSquares += (long)sample * sample;
            sampleCount++;
        }

        var peakDecibels = peak == 0
            ? double.NegativeInfinity
            : 20d * Math.Log10(peak / FullScale);
        UpdateLevelPercent(peakDecibels);

        var frameMeanSquare = sampleCount == 0 ? 0d : (double)sumOfSquares / sampleCount;
        var frameRmsDb = frameMeanSquare <= 0d
            ? double.NegativeInfinity
            : 10d * Math.Log10(frameMeanSquare / (FullScale * FullScale));
        PushMeanSquare(frameMeanSquare);
        var windowRmsDb = ComputeWindowRmsDb();

        // D13: фон обучается только вне attention и только по кадрам ниже эффективного порога
        // (до обновления оценки фона): громкий фон выше порога пресета, но ниже эффективного
        // порога, должен продолжать обучать фон, а громкие кадры выше эффективного — нет.
        var effectiveLoudDb = EffectiveLoudThresholdDb();
        if (_options.AutoCalibrate
            && !IsAttentionActive
            && _windowCount >= _options.AttackFrames
            && windowRmsDb < effectiveLoudDb)
        {
            UpdateNoiseFloor(windowRmsDb);
            effectiveLoudDb = EffectiveLoudThresholdDb();
        }

        var effectiveQuietDb = effectiveLoudDb - (_options.LoudThresholdDb - _options.QuietThresholdDb);

        if (!IsAttentionActive)
        {
            // D4: вход — RMS окна последних AttackFrames кадров (окно должно быть заполнено),
            // а не пик отдельного кадра: одиночные пики в разных кадрах внимания не включают.
            if (_windowCount >= _options.AttackFrames && windowRmsDb >= effectiveLoudDb)
            {
                IsAttentionActive = true;
                _consecutiveQuietFrames = 0;
            }

            return IsAttentionActive;
        }

        // Гистерезис: промежуточный уровень между порогами не снимает и не расходует удержание,
        // а сбрасывает счётчик тихих кадров; выход — только после HoldFrames кадров подряд ниже
        // эффективного порога выхода.
        if (frameRmsDb >= effectiveQuietDb)
        {
            _consecutiveQuietFrames = 0;
        }
        else
        {
            _consecutiveQuietFrames++;
            if (_consecutiveQuietFrames >= _options.HoldFrames)
            {
                IsAttentionActive = false;
            }
        }

        return IsAttentionActive;
    }

    private double EffectiveLoudThresholdDb()
    {
        var loudThresholdDb = _options.LoudThresholdDb;
        if (_options.AutoCalibrate && _noiseFloorDb is { } noiseFloorDb)
        {
            // Смещение пресета сохраняет относительную разницу порогов входов при шумном фоне:
            // VeryLow (+6 дБ) выше, VeryHigh (−6 дБ) ниже относительно Normal.
            var presetOffsetDb = _options.LoudThresholdDb - AudioLevelOptions.DefaultLoudThresholdDb;
            loudThresholdDb = Math.Max(
                loudThresholdDb,
                noiseFloorDb + _options.NoiseFloorMarginDb + presetOffsetDb);
        }

        return loudThresholdDb;
    }

    private void UpdateNoiseFloor(double windowRmsDb)
    {
        var clamped = Math.Clamp(
            windowRmsDb,
            AudioLevelOptions.MinNoiseFloorDb,
            AudioLevelOptions.MaxNoiseFloorDb);
        _noiseFloorDb = _noiseFloorDb is null
            ? clamped
            : Math.Clamp(
                _noiseFloorDb.Value + NoiseFloorSmoothing * (clamped - _noiseFloorDb.Value),
                AudioLevelOptions.MinNoiseFloorDb,
                AudioLevelOptions.MaxNoiseFloorDb);
    }

    private void PushMeanSquare(double meanSquare)
    {
        _meanSquareWindow[_windowWriteIndex] = meanSquare;
        _windowWriteIndex = (_windowWriteIndex + 1) % _meanSquareWindow.Length;
        if (_windowCount < _meanSquareWindow.Length)
        {
            _windowCount++;
        }
    }

    private double ComputeWindowRmsDb()
    {
        if (_windowCount == 0)
        {
            return double.NegativeInfinity;
        }

        var sum = 0d;
        for (var index = 0; index < _windowCount; index++)
        {
            sum += _meanSquareWindow[index];
        }

        var averageMeanSquare = sum / _windowCount;
        return averageMeanSquare <= 0d
            ? double.NegativeInfinity
            : 10d * Math.Log10(averageMeanSquare / (FullScale * FullScale));
    }

    private void ResizeWindow(int capacity)
    {
        var resized = new double[capacity];
        var keep = Math.Min(_windowCount, capacity);
        var start = (_windowWriteIndex - keep + _meanSquareWindow.Length) % _meanSquareWindow.Length;
        for (var index = 0; index < keep; index++)
        {
            resized[index] = _meanSquareWindow[(start + index) % _meanSquareWindow.Length];
        }

        _meanSquareWindow = resized;
        _windowCount = keep;
        _windowWriteIndex = keep % capacity;
    }

    private void UpdateLevelPercent(double decibels)
    {
        var target = double.IsNegativeInfinity(decibels)
            ? 0d
            : Math.Clamp((decibels - LevelFloorDb) / -LevelFloorDb * 100d, 0d, 100d);
        var alpha = target >= _smoothedLevelPercent ? AttackAlpha : ReleaseAlpha;
        _smoothedLevelPercent += alpha * (target - _smoothedLevelPercent);
        var rounded = Math.Round(_smoothedLevelPercent, MidpointRounding.AwayFromZero);
        LevelPercent = (int)Math.Clamp(rounded, 0d, 100d);
    }
}
