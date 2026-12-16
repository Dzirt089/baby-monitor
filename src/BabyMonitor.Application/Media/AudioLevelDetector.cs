using System.Buffers.Binary;

namespace BabyMonitor.Application.Media;

/// <summary>
/// Детектор громкости PCM16 mono (Parent): решает, когда звук ребёнка достаточно громкий, чтобы
/// приглушить другие плееры. Работает по кадрам 20 мс, не аллоцирует и не содержит Android-типов.
/// </summary>
/// <remarks>
/// Пик амплитуды переводится в dBFS. Внимание включается, когда уровень достигает порога входа
/// <see cref="AudioLevelOptions.LoudThresholdDb"/> <see cref="AudioLevelOptions.AttackFrames"/>
/// кадров подряд (одиночный щелчок не считается), и удерживается
/// <see cref="AudioLevelOptions.HoldFrames"/> кадров. Пока уровень не ниже порога выхода
/// <see cref="AudioLevelOptions.QuietThresholdDb"/>, внимание не снимается (гистерезис);
/// снимается после <see cref="AudioLevelOptions.HoldFrames"/> кадров подряд ниже порога выхода.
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

    private readonly AudioLevelOptions _options;
    private int _consecutiveLoudFrames;
    private int _holdFramesRemaining;
    private double _smoothedLevelPercent;

    /// <summary>Создаёт детектор.</summary>
    /// <param name="options">Пороги; null — значения по умолчанию.</param>
    public AudioLevelDetector(AudioLevelOptions? options = null)
    {
        _options = options ?? new AudioLevelOptions();
    }

    /// <summary>Текущее состояние: true — звук громкий, другие плееры нужно приглушить.</summary>
    public bool IsAttentionActive { get; private set; }

    /// <summary>
    /// Сглаженный индикатор уровня звука в процентах (0..100): 0 — тишина или ниже −60 dBFS,
    /// 100 — полная шкала (0 dBFS). Считается независимо от attention.
    /// </summary>
    public int LevelPercent { get; private set; }

    /// <summary>Обрабатывает один PCM16-кадр и возвращает новое состояние attention.</summary>
    /// <param name="pcm16">PCM16 mono little-endian (кадр 20 мс).</param>
    /// <returns>true — звук громкий и удержание активно.</returns>
    public bool Process(ReadOnlySpan<byte> pcm16)
    {
        var peak = PeakAmplitude(pcm16);
        var decibels = peak == 0
            ? double.NegativeInfinity
            : 20d * Math.Log10(peak / FullScale);

        UpdateLevelPercent(decibels);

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

        // Гистерезис: промежуточный уровень между порогами не гасит и не расходует удержание;
        // выход из attention — только после HoldFrames подряд ниже QuietThresholdDb.
        if (decibels >= _options.QuietThresholdDb)
        {
            return true;
        }

        _holdFramesRemaining--;
        if (_holdFramesRemaining <= 0)
        {
            IsAttentionActive = false;
        }

        return IsAttentionActive;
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
