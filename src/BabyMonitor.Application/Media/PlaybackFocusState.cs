using System.Threading;

namespace BabyMonitor.Application.Media;

/// <summary>
/// Потокобезопасное состояние audio focus/attention для Parent-плеера: желание приглушить
/// другие приложения, активность запроса, временный ducking, пауза из-за звонка и потеря
/// внешнего фокуса. Не содержит Android-типов и тестируется без устройства.
/// </summary>
public sealed class PlaybackFocusState
{
    private int _attentionDesired;
    private int _attentionActive;
    private int _focusLost;
    private int _duckActive;
    private int _callPaused;

    /// <summary>Желаемое состояние attention (громкий звук ребёнка).</summary>
    public bool AttentionDesired => Volatile.Read(ref _attentionDesired) == 1;

    /// <summary>Запрошенный transient-focus для приглушения других плееров активен.</summary>
    public bool AttentionActive => Volatile.Read(ref _attentionActive) == 1;

    /// <summary>Другой плеер приглушил нас (LOSS_TRANSIENT_CAN_DUCK).</summary>
    public bool DuckActive => Volatile.Read(ref _duckActive) == 1;

    /// <summary>Внешний Loss/LossTransient: вывод должен ждать возврата фокуса.</summary>
    public bool FocusLost => Volatile.Read(ref _focusLost) == 1;

    /// <summary>Идёт телефонный звонок по AudioManager.Mode.</summary>
    public bool CallPaused => Volatile.Read(ref _callPaused) == 1;

    /// <summary>Можно ли сейчас выводить звук (нет фокусной паузы и звонка).</summary>
    public bool CanOutput => !FocusLost && !CallPaused;

    /// <summary>Фиксирует желание приглушить плееры.</summary>
    public void BeginAttention() => Volatile.Write(ref _attentionDesired, 1);

    /// <summary>
    /// Завершает attention. Внешний <see cref="FocusLost"/> не снимается: если фокус был
    /// потерян (например, из-за другого приложения), вывод не возобновляется до
    /// <see cref="OnFocusGained"/> или окончания звонка.
    /// </summary>
    public AttentionEndResult EndAttention()
    {
        Volatile.Write(ref _attentionDesired, 0);
        Volatile.Write(ref _duckActive, 0);
        var wasActive = Interlocked.Exchange(ref _attentionActive, 0) == 1;
        return new AttentionEndResult(wasActive, CanOutput);
    }

    /// <summary>Внешний Loss/LossTransient: ставит вывод на паузу и снимает активность attention.</summary>
    public void OnFocusLost()
    {
        Volatile.Write(ref _focusLost, 1);
        Volatile.Write(ref _attentionActive, 0);
    }

    /// <summary>Система вернула фокус.</summary>
    public void OnFocusGained()
    {
        Volatile.Write(ref _focusLost, 0);
        Volatile.Write(ref _duckActive, 0);
    }

    /// <summary>Другой плеер попросил нас приглушиться.</summary>
    public void OnLossTransientCanDuck() => Volatile.Write(ref _duckActive, 1);

    /// <summary>Transient-focus для attention успешно получен.</summary>
    public void OnAttentionFocusGranted()
    {
        Volatile.Write(ref _attentionActive, 1);
        Volatile.Write(ref _focusLost, 0);
    }

    /// <summary>
    /// Обновляет состояние звонка. При окончании звонка снимает фокусную паузу, даже если
    /// Gain-callback не пришёл.
    /// </summary>
    /// <param name="inCall">Идёт ли звонок по AudioManager.Mode.</param>
    /// <returns>true, если звонок только что закончился и фокусная пауза снята.</returns>
    public bool UpdateCallState(bool inCall)
    {
        if (inCall)
        {
            Volatile.Write(ref _callPaused, 1);
            return false;
        }

        if (Interlocked.Exchange(ref _callPaused, 0) == 1)
        {
            Volatile.Write(ref _focusLost, 0);
            return true;
        }

        return false;
    }

    /// <summary>Сбрасывает всё состояние при остановке сессии.</summary>
    public void Reset()
    {
        Volatile.Write(ref _attentionDesired, 0);
        Volatile.Write(ref _attentionActive, 0);
        Volatile.Write(ref _focusLost, 0);
        Volatile.Write(ref _duckActive, 0);
        Volatile.Write(ref _callPaused, 0);
    }
}

/// <summary>Результат завершения attention: нужно ли освобождать focus и можно ли возобновить вывод.</summary>
/// <param name="AbandonFocus">Был активен запрошенный attention-focus.</param>
/// <param name="ResumeOutput">Вывод можно возобновлять (не потерян внешний фокус и не идёт звонок).</param>
public readonly record struct AttentionEndResult(bool AbandonFocus, bool ResumeOutput);
