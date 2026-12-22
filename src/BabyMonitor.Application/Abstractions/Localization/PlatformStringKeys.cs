namespace BabyMonitor.Application.Abstractions.Localization;

/// <summary>
/// Имена строковых ресурсов Android (snake_case), используемых адаптерами Platform.Android для
/// пользовательских сообщений об ошибках и состояниях. Значения объявлены в
/// <c>src/BabyMonitor.App/Resources/values/strings.xml</c>; Platform.Android резолвит их по имени
/// через <c>AndroidStringResources.GetRequired</c> (с fallback/исключением при отсутствии), так
/// как слой Platform.Android не ссылается на App. Каждый ключ покрывается guard-тестом
/// <c>AndroidStringResourceTests</c>.
/// </summary>
public static class PlatformStringKeys
{
    /// <summary>Нет разрешения на микрофон: детское устройство не сможет передавать звук.</summary>
    public const string PermissionMicrophoneDenied = "permission_microphone_denied";

    /// <summary>Не удалось выделить буфер захвата звука.</summary>
    public const string AudioCaptureBufferFailed = "audio_capture_buffer_failed";

    /// <summary>Не удалось запустить захват звука.</summary>
    public const string AudioCaptureStartFailed = "audio_capture_start_failed";

    /// <summary>Микрофон не поддерживает формат 48 kHz mono 16 bit.</summary>
    public const string AudioCaptureFormatUnsupported = "audio_capture_format_unsupported";

    /// <summary>Не удалось задать формат захвата 48 kHz mono 16 bit.</summary>
    public const string AudioCaptureFormatFailed = "audio_capture_format_failed";

    /// <summary>Микрофон недоступен: устройство занято или не поддерживает захват.</summary>
    public const string AudioCaptureUnavailable = "audio_capture_unavailable";

    /// <summary>Не удалось открыть микрофон: устройство занято или недоступно.</summary>
    public const string AudioCaptureOpenFailed = "audio_capture_open_failed";

    /// <summary>Не удалось включить запись микрофона.</summary>
    public const string AudioCaptureRecordStartFailed = "audio_capture_record_start_failed";

    /// <summary>Микрофон не перешёл в состояние записи.</summary>
    public const string AudioCaptureRecordStateFailed = "audio_capture_record_state_failed";

    /// <summary>Микрофон не отдаёт данные записи.</summary>
    public const string AudioCaptureNoData = "audio_capture_no_data";

    /// <summary>Захват звука прерван ошибкой устройства.</summary>
    public const string AudioCaptureDeviceError = "audio_capture_device_error";

    /// <summary>Аудиосистема устройства недоступна.</summary>
    public const string AudioPlaybackSystemUnavailable = "audio_playback_system_unavailable";

    /// <summary>Не удалось настроить параметры вывода звука.</summary>
    public const string AudioPlaybackAttributesFailed = "audio_playback_attributes_failed";

    /// <summary>Не удалось выделить буфер воспроизведения звука.</summary>
    public const string AudioPlaybackBufferFailed = "audio_playback_buffer_failed";

    /// <summary>Не удалось запустить воспроизведение звука.</summary>
    public const string AudioPlaybackStartFailed = "audio_playback_start_failed";

    /// <summary>Устройство вывода не поддерживает формат 48 kHz mono 16 bit.</summary>
    public const string AudioPlaybackFormatUnsupported = "audio_playback_format_unsupported";

    /// <summary>Не удалось задать формат воспроизведения 48 kHz mono 16 bit.</summary>
    public const string AudioPlaybackFormatFailed = "audio_playback_format_failed";

    /// <summary>Не удалось открыть устройство вывода звука.</summary>
    public const string AudioPlaybackOpenFailed = "audio_playback_open_failed";

    /// <summary>Устройство вывода звука недоступно.</summary>
    public const string AudioPlaybackDeviceUnavailable = "audio_playback_device_unavailable";

    /// <summary>Воспроизведение остановлено ошибкой устройства.</summary>
    public const string AudioPlaybackDeviceError = "audio_playback_device_error";

    /// <summary>Не удалось запросить аудиофокус для приглушения плееров.</summary>
    public const string AudioPlaybackFocusRequestFailed = "audio_playback_focus_request_failed";

    /// <summary>Аудиофокус занят другим приложением: приглушение недоступно.</summary>
    public const string AudioPlaybackFocusBusy = "audio_playback_focus_busy";

    /// <summary>Не удалось возобновить воспроизведение после возврата аудиофокуса.</summary>
    public const string AudioPlaybackResumeFailed = "audio_playback_resume_failed";

    /// <summary>Мониторинг сети остановлен.</summary>
    public const string ConnectivityMonitorStopped = "connectivity_monitor_stopped";

    /// <summary>Служба сетевого состояния недоступна на устройстве.</summary>
    public const string ConnectivityServiceUnavailable = "connectivity_service_unavailable";

    /// <summary>Не удалось подготовить подписку на изменения сети.</summary>
    public const string ConnectivityRequestFailed = "connectivity_request_failed";

    /// <summary>Не удалось подписаться на изменения сети.</summary>
    public const string ConnectivitySubscribeFailed = "connectivity_subscribe_failed";

    /// <summary>Нет активного сетевого подключения.</summary>
    public const string ConnectivityNoActiveNetwork = "connectivity_no_active_network";

    /// <summary>Не удалось определить возможности сети.</summary>
    public const string ConnectivityCapabilitiesFailed = "connectivity_capabilities_failed";

    /// <summary>Локальная сеть Wi-Fi/Ethernet недоступна.</summary>
    public const string ConnectivityLanUnavailable = "connectivity_lan_unavailable";

    /// <summary>NSD недоступен на устройстве.</summary>
    public const string DiscoveryNsdUnavailable = "discovery_nsd_unavailable";

    /// <summary>Не удалось зарегистрировать NSD-сервис.</summary>
    public const string DiscoveryAdvertiseFailed = "discovery_advertise_failed";

    /// <summary>NSD не подтвердил регистрацию сервиса.</summary>
    public const string DiscoveryAdvertiseUnconfirmed = "discovery_advertise_unconfirmed";

    /// <summary>Не удалось запустить NSD discovery.</summary>
    public const string DiscoveryStartFailed = "discovery_start_failed";

    /// <summary>NSD не подтвердил запуск discovery.</summary>
    public const string DiscoveryStartUnconfirmed = "discovery_start_unconfirmed";

    /// <summary>Ошибка resolve NSD-сервиса.</summary>
    public const string DiscoveryResolveFailed = "discovery_resolve_failed";

    /// <summary>Нет разрешения на камеру: сканирование QR-кода недоступно.</summary>
    public const string PermissionCameraDenied = "permission_camera_denied";

    /// <summary>Нет разрешения на доступ к локальной сети.</summary>
    public const string PermissionLocalNetworkDenied = "permission_local_network_denied";

    /// <summary>Нет разрешения на уведомления: невозможно показать состояние и кнопку «Остановить».</summary>
    public const string PermissionNotificationDenied = "permission_notification_denied";

    /// <summary>Preview камеры недоступен.</summary>
    public const string QrPreviewUnavailable = "qr_preview_unavailable";

    /// <summary>Камера недоступна на устройстве.</summary>
    public const string QrCameraUnavailable = "qr_camera_unavailable";

    /// <summary>Камера не поддерживает YUV_420_888.</summary>
    public const string QrCameraFormatUnsupported = "qr_camera_format_unsupported";

    /// <summary>Не удалось создать поток камеры.</summary>
    public const string QrCameraThreadFailed = "qr_camera_thread_failed";

    /// <summary>Не удалось создать ImageReader камеры.</summary>
    public const string QrFrameReaderFailed = "qr_image_reader_failed";

    /// <summary>Не удалось получить surface для декодирования.</summary>
    public const string QrSurfaceFailed = "qr_surface_failed";

    /// <summary>Не удалось открыть камеру.</summary>
    public const string QrCameraOpenFailed = "qr_camera_open_failed";

    /// <summary>Камера не открылась за отведённое время.</summary>
    public const string QrCameraOpenTimeout = "qr_camera_open_timeout";

    /// <summary>Не удалось создать capture session камеры.</summary>
    public const string QrCaptureSessionFailed = "qr_capture_session_failed";

    /// <summary>Capture session не сконфигурирована вовремя.</summary>
    public const string QrCaptureSessionTimeout = "qr_capture_session_timeout";

    /// <summary>Камера закрыта до запуска preview.</summary>
    public const string QrCameraClosed = "qr_camera_closed";

    /// <summary>Не удалось создать preview request.</summary>
    public const string QrPreviewRequestFailed = "qr_preview_request_failed";

    /// <summary>Не удалось собрать preview request.</summary>
    public const string QrPreviewRequestBuildFailed = "qr_preview_request_build_failed";

    /// <summary>Не удалось запустить сканер QR-кода.</summary>
    public const string QrStartFailed = "qr_start_failed";

    /// <summary>Камера стала недоступна: сканирование остановлено.</summary>
    public const string QrCameraLost = "qr_camera_lost";

    /// <summary>Android Keystore не содержит identity-ключа.</summary>
    public const string SecurityKeystoreKeyMissing = "security_keystore_key_missing";

    /// <summary>Android Keystore не содержит сертификата identity.</summary>
    public const string SecurityKeystoreCertificateMissing = "security_keystore_certificate_missing";

    /// <summary>Android Keystore вернул пустой публичный ключ.</summary>
    public const string SecurityKeystorePublicKeyEmpty = "security_keystore_public_key_empty";

    /// <summary>Android Keystore вернул неподдерживаемый публичный ключ.</summary>
    public const string SecurityKeystorePublicKeyUnsupported = "security_keystore_public_key_unsupported";

    /// <summary>Android Keystore недоступен: не удалось получить identity устройства.</summary>
    public const string SecurityKeystoreUnavailable = "security_keystore_unavailable";

    /// <summary>Не удалось прочитать/сохранить trusted devices.</summary>
    public const string SecurityTrustedStoreFailed = "security_trusted_store_failed";

    /// <summary>Файл обновления не найден.</summary>
    public const string UpdateApkFileNotFound = "update_apk_file_not_found";

    /// <summary>APK обновления не читается.</summary>
    public const string UpdateApkUnreadable = "update_apk_unreadable";

    /// <summary>Обновление относится к другому приложению.</summary>
    public const string UpdateApkPackageMismatch = "update_apk_package_mismatch";

    /// <summary>APK не соответствует манифесту обновления.</summary>
    public const string UpdateApkManifestMismatch = "update_apk_manifest_mismatch";

    /// <summary>Установленное приложение не найдено.</summary>
    public const string UpdateApkInstalledNotFound = "update_apk_installed_not_found";

    /// <summary>Версия обновления не новее установленной.</summary>
    public const string UpdateApkVersionNotNewer = "update_apk_version_not_newer";

    /// <summary>Подпись APK не совпадает с установленным приложением.</summary>
    public const string UpdateApkSignatureMismatch = "update_apk_signature_mismatch";

    /// <summary>Разрешите установку из неизвестных источников в настройках и повторите.</summary>
    public const string UpdateApkUnknownSourcesRequired = "update_apk_unknown_sources_required";

    /// <summary>Не удалось проверить обновление.</summary>
    public const string UpdateApkCheckFailed = "update_apk_check_failed";

    /// <summary>PackageInstaller недоступен на устройстве.</summary>
    public const string UpdateApkInstallerUnavailable = "update_apk_installer_unavailable";

    /// <summary>Не удалось открыть сессию установки.</summary>
    public const string UpdateApkSessionOpenFailed = "update_apk_session_open_failed";

    /// <summary>Не удалось создать статус установки.</summary>
    public const string UpdateApkStatusCreateFailed = "update_apk_status_create_failed";

    /// <summary>Не удалось запустить установку обновления.</summary>
    public const string UpdateApkInstallStartFailed = "update_apk_install_start_failed";
}
