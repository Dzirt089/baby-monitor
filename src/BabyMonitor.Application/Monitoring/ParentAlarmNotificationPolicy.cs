namespace BabyMonitor.Application.Monitoring;

/// <summary>
/// Политика уведомления-тревоги Parent: поднимает тревогу только на переходе false→true,
/// учитывает подтверждение «Понял» и не позволяет повторно поднять ту же тревогу до её снятия
/// или сброса. Не зависит от Android-типов.
/// </summary>
public sealed class ParentAlarmNotificationPolicy
{
    private readonly object _sync = new();
    private bool _isActive;
    private bool _isAcknowledged;

    /// <summary>Тревога поднята и ещё не снята/не подтверждена.</summary>
    public bool IsActive
    {
        get
        {
            lock (_sync)
            {
                return _isActive;
            }
        }
    }

    /// <summary>Текущая тревога подтверждена пользователем и ждёт снятия (false) или сброса.</summary>
    public bool IsAcknowledged
    {
        get
        {
            lock (_sync)
            {
                return _isAcknowledged;
            }
        }
    }

    /// <summary>
    /// Применяет текущее состояние тревоги от media-сеанса.
    /// </summary>
    /// <param name="active">Активна ли тревога Parent сейчас.</param>
    /// <returns>Действие для платформы.</returns>
    public ParentAlarmNotificationAction Update(bool active)
    {
        lock (_sync)
        {
            if (active)
            {
                if (_isActive)
                {
                    return ParentAlarmNotificationAction.None;
                }

                if (_isAcknowledged)
                {
                    // Подтверждённую тревогу не переподнимаем, пока она не станет false или не будет Reset.
                    return ParentAlarmNotificationAction.None;
                }

                _isActive = true;
                return ParentAlarmNotificationAction.Raise;
            }

            if (_isAcknowledged)
            {
                // Снятие тревоги после подтверждения: закрываем цикл, следующий true снова поднимет.
                _isActive = false;
                _isAcknowledged = false;
                return ParentAlarmNotificationAction.Cancel;
            }

            if (_isActive)
            {
                _isActive = false;
                return ParentAlarmNotificationAction.Cancel;
            }

            return ParentAlarmNotificationAction.None;
        }
    }

    /// <summary>
    /// Пользователь нажал «Понял»: снимает активную тревогу и запоминает подтверждение.
    /// </summary>
    /// <returns>Действие для платформы.</returns>
    public ParentAlarmNotificationAction Acknowledge()
    {
        lock (_sync)
        {
            if (!_isActive)
            {
                return ParentAlarmNotificationAction.None;
            }

            _isActive = false;
            _isAcknowledged = true;
            return ParentAlarmNotificationAction.Cancel;
        }
    }

    /// <summary>Полный сброс политики (новый запуск сервиса / смена сессии).</summary>
    public void Reset()
    {
        lock (_sync)
        {
            _isActive = false;
            _isAcknowledged = false;
        }
    }
}
