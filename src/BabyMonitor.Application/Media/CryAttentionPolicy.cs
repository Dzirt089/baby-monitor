namespace BabyMonitor.Application.Media;

/// <summary>
/// Политика подтверждения плача по вероятностям нейроклассификатора (D14): вход в активное
/// состояние после <c>confirmations</c> подряд значений не ниже порога входа, удержание —
/// пока вероятность не ниже порога выхода, выход — при значении ниже порога выхода.
/// Пороги — вероятности 0…1 и задаются пресетом чувствительности
/// (<see cref="AudioSensitivityPresets.GetCryThresholds"/>).
/// </summary>
public sealed class CryAttentionPolicy
{
    private readonly int _confirmations;
    private double _enterThreshold;
    private double _exitThreshold;
    private int _consecutiveHigh;

    /// <summary>Создаёт политику подтверждения плача.</summary>
    /// <param name="enterThreshold">Порог входа (вероятность 0…1).</param>
    /// <param name="exitThreshold">Порог выхода (вероятность 0…1, не выше порога входа).</param>
    /// <param name="confirmations">Сколько подряд значений ≥ порога входа нужно для активации (≥ 1).</param>
    /// <exception cref="ArgumentOutOfRangeException">Пороги вне 0…1, NaN или exit &gt; enter; confirmations &lt; 1.</exception>
    public CryAttentionPolicy(double enterThreshold, double exitThreshold, int confirmations = 2)
    {
        if (confirmations < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(confirmations), confirmations, "Нужно хотя бы одно подтверждение.");
        }

        ValidateThresholds(enterThreshold, exitThreshold);
        _confirmations = confirmations;
        _enterThreshold = enterThreshold;
        _exitThreshold = exitThreshold;
    }

    /// <summary>true — плач подтверждён и удерживается по гистерезису.</summary>
    public bool IsActive { get; private set; }

    /// <summary>
    /// Применяет новые пороги на лету (смена пресета чувствительности). Текущее активное
    /// состояние не сбрасывается: следующее наблюдение сравнит вероятность с новыми порогами.
    /// </summary>
    /// <param name="enterThreshold">Новый порог входа (0…1).</param>
    /// <param name="exitThreshold">Новый порог выхода (0…1, не выше порога входа).</param>
    /// <exception cref="ArgumentOutOfRangeException">Пороги вне 0…1, NaN или exit &gt; enter.</exception>
    public void UpdateThresholds(double enterThreshold, double exitThreshold)
    {
        ValidateThresholds(enterThreshold, exitThreshold);
        _enterThreshold = enterThreshold;
        _exitThreshold = exitThreshold;
    }

    /// <summary>
    /// Обрабатывает очередную вероятность классификатора и возвращает новое состояние.
    /// NaN и ±∞ трактуются как 0 (нечисловой результат не подтверждает плач и сбрасывает
    /// подтверждение).
    /// </summary>
    /// <param name="probability">Вероятность плача 0…1.</param>
    /// <returns>true — плач подтверждён и удерживается.</returns>
    public bool Observe(float probability)
    {
        // Вероятность классификатора — float, пороги заданы double: сравниваем в точности float,
        // чтобы значение ровно равное порогу (например, 0.35f) не считалось ниже из-за
        // двоичного представления double.
        var value = float.IsFinite(probability) ? probability : 0f;
        var enterThreshold = (float)_enterThreshold;
        var exitThreshold = (float)_exitThreshold;
        if (IsActive)
        {
            if (value < exitThreshold)
            {
                IsActive = false;
                _consecutiveHigh = 0;
            }

            return IsActive;
        }

        if (value >= enterThreshold)
        {
            _consecutiveHigh++;
            if (_consecutiveHigh >= _confirmations)
            {
                IsActive = true;
                _consecutiveHigh = 0;
            }
        }
        else
        {
            _consecutiveHigh = 0;
        }

        return IsActive;
    }

    /// <summary>Сбрасывает подтверждение и активное состояние (например, при выключении ИИ).</summary>
    public void Reset()
    {
        IsActive = false;
        _consecutiveHigh = 0;
    }

    private static void ValidateThresholds(double enterThreshold, double exitThreshold)
    {
        if (!double.IsFinite(enterThreshold) || enterThreshold < 0d || enterThreshold > 1d)
        {
            throw new ArgumentOutOfRangeException(nameof(enterThreshold), enterThreshold, "Порог входа должен быть в диапазоне 0…1.");
        }

        if (!double.IsFinite(exitThreshold) || exitThreshold < 0d || exitThreshold > 1d)
        {
            throw new ArgumentOutOfRangeException(nameof(exitThreshold), exitThreshold, "Порог выхода должен быть в диапазоне 0…1.");
        }

        if (exitThreshold > enterThreshold)
        {
            throw new ArgumentOutOfRangeException(nameof(exitThreshold), exitThreshold, "Порог выхода не может быть выше порога входа.");
        }
    }
}
