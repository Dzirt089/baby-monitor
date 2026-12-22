using System.Buffers.Binary;
using BabyMonitor.Application.Abstractions.Audio;

namespace BabyMonitor.Application.Media;

/// <summary>
/// Чистая (без Android) обработка PCM-кадра Child перед Opus-кодированием и локальным
/// индикатором уровня: оценка RMS исходного кадра в dBFS, адаптивный гейт по фоновому шуму
/// (при включённой автокалибровке) и усиление по пресету чувствительности с клиппингом к short.
/// Не аллоцирует на горячем пути и изменяет переданный буфер на месте.
/// </summary>
public sealed class ChildAudioProcessor
{
    private const double FullScale = 32768d;

    /// <summary>Порог гейта относительно оценки фона: кадр тише фона + 6 дБ ослабляется.</summary>
    private const double GateMarginDb = 6d;

    /// <summary>Множитель ослабления кадра ниже порога гейта.</summary>
    private const double GateAttenuation = 0.2d;

    /// <summary>Шаг EMA оценки фонового шума при медленном росте оценки.</summary>
    private const double NoiseFloorSmoothing = 0.02d;

    /// <summary>
    /// Шаг быстрого снижения оценки фона: громкий первый кадр (плач в момент старта) не должен
    /// надолго запирать гейт, когда звук стихает.
    /// </summary>
    private const double NoiseFallSmoothing = 0.25d;

    /// <summary>
    /// Верхняя граница порога гейта: громкие звуки (плач/речь) выше −30 dBFS не глушатся, даже
    /// если оценка фона ошибочно инициализирована громким кадром.
    /// </summary>
    private const double GateCeilingDb = -30d;

    private const double MinNoiseFloorDb = -60d;
    private const double MaxNoiseFloorDb = -20d;

    private volatile AudioDetectionSettingsSnapshot _settings = AudioDetectionSettingsSnapshot.Default;
    private double? _noiseFloorDb;

    /// <summary>Создаёт процессор с настройками по умолчанию (<see cref="AudioDetectionSettingsSnapshot.Default"/>).</summary>
    public ChildAudioProcessor()
    {
    }

    /// <summary>
    /// Применяет новые настройки на лету. Оценка фона сохраняется между сменами настроек.
    /// </summary>
    /// <param name="settings">Новый снимок настроек.</param>
    /// <exception cref="ArgumentNullException"><paramref name="settings"/> равен null.</exception>
    public void UpdateSettings(AudioDetectionSettingsSnapshot settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
    }

    /// <summary>
    /// Обрабатывает один PCM16 mono little-endian кадр 20 мс (48 кГц) на месте: адаптивный гейт
    /// (если включена автокалибровка) и усиление пресета с клиппингом к диапазону short.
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

        var gateFactor = 1d;
        if (settings.AutoCalibrate)
        {
            if (_noiseFloorDb is null)
            {
                _noiseFloorDb = ClampNoiseFloor(frameRmsDb);
            }
            else if (frameRmsDb < _noiseFloorDb.Value)
            {
                var clampedQuietDb = ClampNoiseFloor(frameRmsDb);
                _noiseFloorDb = ClampNoiseFloor(
                    _noiseFloorDb.Value + NoiseFallSmoothing * (clampedQuietDb - _noiseFloorDb.Value));
            }
            else if (frameRmsDb < _noiseFloorDb.Value + GateMarginDb)
            {
                var clampedFrameDb = ClampNoiseFloor(frameRmsDb);
                _noiseFloorDb = ClampNoiseFloor(
                    _noiseFloorDb.Value + NoiseFloorSmoothing * (clampedFrameDb - _noiseFloorDb.Value));
            }

            var gateThresholdDb = Math.Min(_noiseFloorDb.Value + GateMarginDb, GateCeilingDb);
            if (frameRmsDb < gateThresholdDb)
            {
                gateFactor = GateAttenuation;
            }
        }

        var gain = AudioSensitivityPresets.GetCaptureGain(settings.Sensitivity) * gateFactor;
        if (gain == 1d)
        {
            // Normal без гейта: кадр остаётся точной копией исходного (без лишних проходов).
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

    private static double ClampNoiseFloor(double decibels) =>
        Math.Clamp(decibels, MinNoiseFloorDb, MaxNoiseFloorDb);
}
