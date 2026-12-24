using System.Buffers.Binary;
using BabyMonitor.Application.Abstractions.Audio;

namespace BabyMonitor.Application.Media;

/// <summary>
/// Чистая (без Android) обработка PCM-кадра Child перед Opus-кодированием и локальным
/// индикатором уровня: оценка RMS исходного кадра в dBFS, адаптивный шумовой подавитель
/// с мягким коленом (soft-knee) и плавными attack/release при включённой автокалибровке,
/// затем усиление по пресету чувствительности с клиппингом к short. Не аллоцирует на горячем
/// пути и изменяет переданный буфер на месте.
/// </summary>
/// <remarks>
/// <para>
/// Оценка шумового пола обновляется по RMS кадра: быстрый спад (0.25) на тихих кадрах и
/// медленный рост (0.02) только на кадрах ниже порога подавления, чтобы громкий плач/речь не
/// поднимали оценку фона. Спад ограничен снизу −60 dBFS, рост — сверху −20 dBFS; порог
/// подавления ограничен сверху −30 dBFS, поэтому громкий сигнал выше −30 dBFS всегда проходит
/// без ослабления.
/// </para>
/// <para>
/// Выше порога целевой коэффициент подавления равен 1.0; ниже порога он линейно (в дБ) уходит
/// к <see cref="MinGain"/> на ширине <see cref="KneeDb"/>. Фактический коэффициент сглаживается
/// по кадрам: ослабление нарастает с <see cref="AttackAlpha"/>, открытие обратно к 1.0 — с
/// <see cref="ReleaseAlpha"/>, чтобы переход от громкого кадра к тихому был плавным.
/// </para>
/// </remarks>
public sealed class ChildAudioProcessor
{
    private const double FullScale = 32768d;

    /// <summary>Порог подавления относительно оценки фона: кадр тише фона + 6 дБ ослабляется.</summary>
    private const double GateMarginDb = 6d;

    /// <summary>
    /// Верхняя граница порога подавления: громкие звуки (плач/речь) выше −30 dBFS не глушатся,
    /// даже если оценка фона ошибочно инициализирована громким кадром.
    /// </summary>
    private const double GateCeilingDb = -30d;

    /// <summary>Минимальный коэффициент подавления (≈ −30.5 дБ).</summary>
    private const double MinGain = 0.03d;

    /// <summary>Ширина мягкого колена в дБ: ниже порога на эту величину достигается MinGain.</summary>
    private const double KneeDb = 6d;

    /// <summary>Шаг сглаживания при нарастании ослабления (громкий → тихий): плавная атака.</summary>
    private const double AttackAlpha = 0.4d;

    /// <summary>Шаг сглаживания при открытии подавителя (тихий → громкий): быстрое, но плавное.</summary>
    private const double ReleaseAlpha = 0.6d;

    /// <summary>Порог срабатывания точного совпадения коэффициента с целевым.</summary>
    private const double GainSnapThreshold = 1e-4d;

    /// <summary>Шаг EMA оценки фонового шума при медленном росте оценки.</summary>
    private const double NoiseFloorSmoothing = 0.02d;

    /// <summary>
    /// Шаг быстрого снижения оценки фона: громкий первый кадр (плач в момент старта) не должен
    /// надолго запирать подавитель, когда звук стихает.
    /// </summary>
    private const double NoiseFallSmoothing = 0.25d;

    private const double MinNoiseFloorDb = -60d;
    private const double MaxNoiseFloorDb = -20d;

    private static readonly double MinGainDb = 20d * Math.Log10(MinGain);

    private volatile AudioDetectionSettingsSnapshot _settings = AudioDetectionSettingsSnapshot.Default;
    private double? _noiseFloorDb;
    private double _suppressionGain = 1d;

    /// <summary>Создаёт процессор с настройками по умолчанию (<see cref="AudioDetectionSettingsSnapshot.Default"/>).</summary>
    public ChildAudioProcessor()
    {
    }

    /// <summary>
    /// Применяет новые настройки на лету. Оценка фона сохраняется между сменами настроек;
    /// при выключении автокалибровки подавление отключается (остаётся только пресет усиления).
    /// </summary>
    /// <param name="settings">Новый снимок настроек.</param>
    /// <exception cref="ArgumentNullException"><paramref name="settings"/> равен null.</exception>
    public void UpdateSettings(AudioDetectionSettingsSnapshot settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
        if (!settings.AutoCalibrate)
        {
            _suppressionGain = 1d;
        }
    }

    /// <summary>
    /// Обрабатывает один PCM16 mono little-endian кадр 20 мс (48 кГц) на месте: адаптивный
    /// шумовой подавитель (если включена автокалибровка) и усиление пресета с клиппингом к
    /// диапазону short.
    /// </summary>
    /// <param name="pcm16">Буфер PCM16 ровно на один кадр 20 мс.</param>
    /// <exception cref="ArgumentException">Длина буфера не равна кадру 20 мс.</exception>
    public void ProcessFrame(Span<byte> pcm16)
    {
        var expectedBytes = AudioFormat.Default.Frame20MsBytes;
        if (pcm16.Length != expectedBytes)
        {
            throw new ArgumentException(
                $"Ожидался PCM-кадр 20 мс ({expectedBytes} байт), получено {pcm16.Length}.",
                nameof(pcm16));
        }

        var settings = _settings;
        long sumOfSquares = 0;
        var sampleCount = pcm16.Length / sizeof(short);
        for (var offset = 0; offset < pcm16.Length; offset += sizeof(short))
        {
            var sample = BinaryPrimitives.ReadInt16LittleEndian(pcm16[offset..]);
            sumOfSquares += (long)sample * sample;
        }

        var meanSquare = sampleCount == 0 ? 0d : (double)sumOfSquares / sampleCount;
        var frameRmsDb = meanSquare <= 0d
            ? double.NegativeInfinity
            : 10d * Math.Log10(meanSquare / (FullScale * FullScale));

        var suppressionGain = 1d;
        if (settings.AutoCalibrate)
        {
            UpdateNoiseFloor(frameRmsDb);
            var thresholdDb = Math.Min(_noiseFloorDb!.Value + GateMarginDb, GateCeilingDb);
            var targetGain = ComputeTargetGain(frameRmsDb, thresholdDb);
            suppressionGain = SmoothGain(targetGain);
        }

        var gain = AudioSensitivityPresets.GetCaptureGain(settings.Sensitivity) * suppressionGain;
        if (gain == 1d)
        {
            // Normal без подавления: кадр остаётся точной копией исходного (без лишних проходов).
            return;
        }

        for (var offset = 0; offset < pcm16.Length; offset += sizeof(short))
        {
            var sample = BinaryPrimitives.ReadInt16LittleEndian(pcm16[offset..]);
            var scaled = Math.Clamp(
                Math.Round(sample * gain, MidpointRounding.AwayFromZero),
                short.MinValue,
                short.MaxValue);
            BinaryPrimitives.WriteInt16LittleEndian(pcm16[offset..], (short)scaled);
        }
    }

    private void UpdateNoiseFloor(double frameRmsDb)
    {
        if (_noiseFloorDb is null)
        {
            _noiseFloorDb = ClampNoiseFloor(frameRmsDb);
            return;
        }

        var floorDb = _noiseFloorDb.Value;
        var thresholdDb = Math.Min(floorDb + GateMarginDb, GateCeilingDb);
        if (frameRmsDb < floorDb)
        {
            var clampedQuietDb = ClampNoiseFloor(frameRmsDb);
            _noiseFloorDb = ClampNoiseFloor(
                floorDb + NoiseFallSmoothing * (clampedQuietDb - floorDb));
        }
        else if (frameRmsDb < thresholdDb)
        {
            var clampedFrameDb = ClampNoiseFloor(frameRmsDb);
            _noiseFloorDb = ClampNoiseFloor(
                floorDb + NoiseFloorSmoothing * (clampedFrameDb - floorDb));
        }
    }

    private static double ComputeTargetGain(double frameRmsDb, double thresholdDb)
    {
        if (frameRmsDb >= thresholdDb)
        {
            return 1d;
        }

        // Soft-knee: линейно в дБ от 0 до MinGainDb на ширине KneeDb ниже порога. Бесконечное
        // затухание (тишина) и NaN трактуются как максимальное подавление.
        var belowDb = thresholdDb - frameRmsDb;
        var amount = double.IsNaN(belowDb)
            ? 1d
            : Math.Clamp(belowDb / KneeDb, 0d, 1d);
        var attenuationDb = MinGainDb * amount;
        return Math.Pow(10d, attenuationDb / 20d);
    }

    private double SmoothGain(double targetGain)
    {
        var current = _suppressionGain;
        if (Math.Abs(targetGain - current) <= GainSnapThreshold)
        {
            _suppressionGain = targetGain;
            return targetGain;
        }

        var alpha = targetGain < current ? AttackAlpha : ReleaseAlpha;
        _suppressionGain = current + alpha * (targetGain - current);
        return _suppressionGain;
    }

    private static double ClampNoiseFloor(double decibels) =>
        Math.Clamp(decibels, MinNoiseFloorDb, MaxNoiseFloorDb);
}
