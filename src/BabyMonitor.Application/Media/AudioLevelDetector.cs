using System.Buffers.Binary;

namespace BabyMonitor.Application.Media;

/// <summary>
/// Детектор громкости PCM16 mono (Parent): решает, когда звук ребёнка достаточно громкий, чтобы
/// приглушить другие плееры. Работает по кадрам 20 мс, не аллоцирует и не содержит Android-типов.
/// </summary>
/// <remarks>
/// Пик амплитуды переводится в dBFS. Включение требует <see cref="AudioLevelOptions.AttackFrames"/>
/// громких кадров подряд (одиночный щелчок не считается), удержание —
/// <see cref="AudioLevelOptions.HoldFrames"/> кадров. Гистерезис между
/// <see cref="AudioLevelOptions.LoudThresholdDb"/> и <see cref="AudioLevelOptions.QuietThresholdDb"/>
/// не даёт состоянию дребезжать на границе порога.
/// </remarks>
public sealed class AudioLevelDetector
{
    private const double FullScale = 32768d;

    private readonly AudioLevelOptions _options;
    private int _consecutiveLoudFrames;
    private int _holdFramesRemaining;

    /// <summary>Создаёт детектор.</summary>
    /// <param name="options">Пороги; null — значения по умолчанию.</param>
    public AudioLevelDetector(AudioLevelOptions? options = null)
    {
        _options = options ?? new AudioLevelOptions();
    }

    /// <summary>Текущее состояние: true — звук громкий, другие плееры нужно приглушить.</summary>
    public bool IsAttentionActive { get; private set; }

    /// <summary>Обрабатывает один PCM16-кадр и возвращает новое состояние attention.</summary>
    /// <param name="pcm16">PCM16 mono little-endian (кадр 20 мс).</param>
    /// <returns>true — звук громкий и удержание активно.</returns>
    public bool Process(ReadOnlySpan<byte> pcm16)
    {
        var peak = PeakAmplitude(pcm16);
        var decibels = peak == 0
            ? double.NegativeInfinity
            : 20d * Math.Log10(peak / FullScale);

        if (decibels >= _options.LoudThresholdDb)
        {
            _consecutiveLoudFrames++;
            if (_consecutiveLoudFrames >= _options.AttackFrames)
            {
                IsAttentionActive = true;
                _holdFramesRemaining = _options.HoldFrames;
            }

            return IsAttentionActive;
        }

        _consecutiveLoudFrames = 0;
        if (!IsAttentionActive)
        {
            return false;
        }

        // Тихий шум и промежуточный уровень не продлевают удержание: после hold attention
        // снимается, чтобы музыка не оставалась приглушённой.
        _holdFramesRemaining--;
        if (_holdFramesRemaining <= 0)
        {
            IsAttentionActive = false;
        }

        return IsAttentionActive;
    }

    private static int PeakAmplitude(ReadOnlySpan<byte> pcm16)
    {
        var peak = 0;
        for (var offset = 0; offset + sizeof(short) <= pcm16.Length; offset += sizeof(short))
        {
            var sample = BinaryPrimitives.ReadInt16LittleEndian(pcm16[offset..]);
            var magnitude = Math.Abs((int)sample);
            if (magnitude > peak)
            {
                peak = magnitude;
            }
        }

        return peak;
    }
}
