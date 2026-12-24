namespace BabyMonitor.Application.Platform;

/// <summary>План обработки alarm Parent при остановке foreground-сессии/сервиса.</summary>
/// <param name="StopSound">Останавливать ли Ringtone/повтор тревоги.</param>
/// <param name="ResetPolicy">Сбрасывать ли политику ParentAlarmNotificationPolicy.</param>
/// <param name="CancelNotification">Снимать ли standalone alarm-уведомление.</param>
public readonly record struct ParentAlarmDismissPlan(bool StopSound, bool ResetPolicy, bool CancelNotification);

/// <summary>
/// Чистая политика жизни тревоги Parent: терминальный Failed Parent с поднятой тревогой
/// сохраняет звук и уведомление до «Понял»/явной остановки/нового запуска.
/// </summary>
public static class ParentAlarmStopPolicy
{
    /// <summary>
    /// Нужно ли сохранить сервис и звук тревоги при терминальном Failed снимке.
    /// </summary>
    /// <param name="isParent">Снимок относится к роли Parent.</param>
    /// <param name="parentAlarmActive">Media-снимок сообщает об активной потере связи Parent.</param>
    /// <param name="alarmRaised">Тревога реально поднята политикой (не подтверждена ранее).</param>
    /// <returns><see langword="true"/>, если тревога должна звучать до «Понял».</returns>
    public static bool ShouldRetainAlarmOnTerminalFailure(bool isParent, bool parentAlarmActive, bool alarmRaised) =>
        isParent && parentAlarmActive && alarmRaised;

    /// <summary>Вычисляет план остановки alarm Parent.</summary>
    /// <param name="keepAlarmOnStop">Терминальный Failed Parent сохраняет тревогу до «Понял».</param>
    /// <param name="ownsSession">Экземпляр сервиса владеет сессией (не bind-only).</param>
    /// <param name="explicitStop">Пользователь явно остановил сессию (ActionStop).</param>
    /// <returns>Действия, которые нужно выполнить при остановке.</returns>
    public static ParentAlarmDismissPlan DecideDismiss(bool keepAlarmOnStop, bool ownsSession, bool explicitStop)
    {
        if (explicitStop)
        {
            return new ParentAlarmDismissPlan(StopSound: true, ResetPolicy: true, CancelNotification: true);
        }

        if (keepAlarmOnStop)
        {
            return new ParentAlarmDismissPlan(StopSound: false, ResetPolicy: false, CancelNotification: false);
        }

        return new ParentAlarmDismissPlan(StopSound: true, ResetPolicy: true, CancelNotification: ownsSession);
    }
}
