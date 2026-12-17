namespace BabyMonitor.Application.Monitoring;

/// <summary>Действие, которое политика тревоги Parent требует от платформы уведомлений.</summary>
public enum ParentAlarmNotificationAction
{
    /// <summary>Ничего не менять: состояние тревоги и подтверждения не изменилось.</summary>
    None,

    /// <summary>Поднять тревогу: показать уведомление и запустить звук.</summary>
    Raise,

    /// <summary>Снять тревогу: убрать уведомление и остановить звук.</summary>
    Cancel
}
