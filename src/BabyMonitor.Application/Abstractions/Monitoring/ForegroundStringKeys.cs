namespace BabyMonitor.Application.Abstractions.Monitoring;

/// <summary>
/// Имена строковых ресурсов Android (snake_case), используемых вес
/// foreground-сервисом мониторинга и его host-адаптером. Ресурсы объявлены в
/// <c>src/BabyMonitor.App/Resources/values/strings.xml</c>; Platform.Android резолвит их по имени
/// через AndroidStringResources (по имени из Application, c fallback), так как Platform.Android не
/// ссылается на слой App. Каждый ключ покрывается guard-тестом <c>AndroidStringResourceTests</c>.
/// </summary>
public static class ForegroundStringKeys
{
    /// <summary>Имя канала постоянного уведомления мониторинга (API 26+).</summary>
    public const string ChannelName = "fg_channel_name";

    /// <summary>Описание канала постоянного уведомления мониторинга.</summary>
    public const string ChannelDescription = "fg_channel_description";

    /// <summary>Заголовок уведомления в режиме ребёнка (Child).</summary>
    public const string TitleChild = "fg_title_child";

    /// <summary>Заголовок уведомления в режиме родителя (Parent).</summary>
    public const string TitleParent = "fg_title_parent";

    /// <summary>Текст уведомления: мониторинг активен.</summary>
    public const string TextRunning = "fg_text_running";

    /// <summary>Текст уведомления: подключение.</summary>
    public const string TextConnecting = "fg_text_connecting";

    /// <summary>Текст уведомления: звук передаётся.</summary>
    public const string TextMediaFlowing = "fg_text_media_flowing";

    /// <summary>Текст уведомления: связь ухудшилась.</summary>
    public const string TextDegraded = "fg_text_degraded";

    /// <summary>Текст уведомления: переподключение.</summary>
    public const string TextReconnecting = "fg_text_reconnecting";

    /// <summary>Текст уведомления: мониторинг остановлен.</summary>
    public const string TextStopped = "fg_text_stopped";

    /// <summary>Текст уведомления: тревога «Связь потеряна» (Parent).</summary>
    public const string TextParentAlarm = "fg_text_parent_alarm";

    /// <summary>Подпись действия Stop в постоянном уведомлении.</summary>
    public const string ActionStopLabel = "fg_action_stop_label";

    /// <summary>Сообщение о том, что media-сеанс завершился ошибкой.</summary>
    public const string MediaFailureMessage = "fg_media_failure_message";

    /// <summary>Имя канала тревоги связи (Parent, API 26+).</summary>
    public const string AlarmChannelName = "fg_alarm_channel_name";

    /// <summary>Описание канала тревоги связи (Parent).</summary>
    public const string AlarmChannelDescription = "fg_alarm_channel_description";

    /// <summary>Заголовок alarm-уведомления: связь потеряна.</summary>
    public const string AlarmTitle = "fg_alarm_title";

    /// <summary>Текст alarm-уведомления: проверьте соединение.</summary>
    public const string AlarmText = "fg_alarm_text";

    /// <summary>Подпись действия подтверждения тревоги «Понял».</summary>
    public const string AlarmAcknowledgeLabel = "fg_alarm_acknowledge_label";

    /// <summary>Ошибка: не удалось запустить foreground service.</summary>
    public const string ErrorStartUnavailable = "fg_error_start_unavailable";

    /// <summary>Ошибка: media-сеанс недоступен (composition root не инициализирован).</summary>
    public const string ErrorMediaAdapterFailure = "fg_error_media_adapter_failure";

    /// <summary>Ошибка хоста: роль не поддерживает foreground-мониторинг.</summary>
    public const string HostInvalidRole = "fg_host_invalid_role";

    /// <summary>Ошибка хоста: запуск мониторинга возможен только при видимом экране.</summary>
    public const string HostBackgroundStartDenied = "fg_host_background_start_denied";

    /// <summary>Ошибка хоста: уже запущена сессия с другой ролью.</summary>
    public const string HostAlreadyRunning = "fg_host_already_running";

    /// <summary>Ошибка хоста: сервис не подтвердил запуск.</summary>
    public const string HostStartUnconfirmed = "fg_host_start_unconfirmed";

    /// <summary>Ошибка хоста: Android запретил запуск из фона.</summary>
    public const string HostStartNotAllowed = "fg_host_start_not_allowed";

    /// <summary>Ошибка хоста: не удалось запустить foreground service.</summary>
    public const string HostStartFailed = "fg_host_start_failed";

    /// <summary>Ошибка хоста: нет активной foreground-сессии.</summary>
    public const string HostNotRunning = "fg_host_not_running";

    /// <summary>Ошибка хоста: сервис не подтвердил остановку.</summary>
    public const string HostStopUnconfirmed = "fg_host_stop_unconfirmed";

    /// <summary>Ошибка хоста: не удалось остановить foreground service.</summary>
    public const string HostStopFailed = "fg_host_stop_failed";

    /// <summary>Ошибка хоста: не удалось подтвердить тревогу Parent.</summary>
    public const string HostAcknowledgeFailed = "fg_host_ack_failed";

    /// <summary>Ошибка хоста: foreground-сессия остановлена.</summary>
    public const string HostDisposed = "fg_host_disposed";

    /// <summary>Ошибка хоста: не удалось подключиться к foreground service.</summary>
    public const string HostBindFailed = "fg_host_bind_failed";

    /// <summary>Ошибка хоста: Android отклонил привязку к foreground service.</summary>
    public const string HostBindRejected = "fg_host_bind_rejected";

    /// <summary>Ошибка хоста: таймаут подключения к foreground service.</summary>
    public const string HostBindTimeout = "fg_host_bind_timeout";

    /// <summary>Ошибка хоста: foreground service был остановлен системой.</summary>
    public const string HostServiceStoppedBySystem = "fg_host_service_stopped_by_system";
}
