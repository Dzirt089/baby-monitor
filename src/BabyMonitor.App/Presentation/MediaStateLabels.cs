using BabyMonitor.Application.Media;

namespace BabyMonitor.App.Presentation;

/// <summary>
/// Русские подписи состояний media-сеанса для экранов мониторинга и диагностики.
/// UI не показывает сырые имена enum <see cref="MediaSessionState"/>.
/// </summary>
internal static class MediaStateLabels
{
    /// <summary>
    /// Возвращает ресурс строки с русской подписью для состояния media-сеанса.
    /// </summary>
    /// <param name="state">Состояние media-сеанса.</param>
    /// <returns>Идентификатор строкового ресурса; для неизвестного значения — «не запущена».</returns>
    public static int ToResourceId(MediaSessionState state) => state switch
    {
        MediaSessionState.Idle => Resource.String.monitoring_media_state_idle,
        MediaSessionState.Starting => Resource.String.monitoring_media_state_starting,
        MediaSessionState.Advertising => Resource.String.monitoring_media_state_advertising,
        MediaSessionState.Discovering => Resource.String.monitoring_media_state_discovering,
        MediaSessionState.Connecting => Resource.String.monitoring_media_state_connecting,
        MediaSessionState.Connected => Resource.String.monitoring_media_state_connected,
        MediaSessionState.MediaFlowing => Resource.String.monitoring_media_state_media_flowing,
        MediaSessionState.Degraded => Resource.String.monitoring_media_state_degraded,
        MediaSessionState.Reconnecting => Resource.String.monitoring_media_state_reconnecting,
        MediaSessionState.Stopping => Resource.String.monitoring_media_state_stopping,
        MediaSessionState.Stopped => Resource.String.monitoring_media_state_stopped,
        MediaSessionState.Failed => Resource.String.monitoring_media_state_failed,
        _ => Resource.String.monitoring_media_state_idle
    };
}
