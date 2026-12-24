using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Media;

/// <summary>
/// Immutable снимок media-сеанса для presentation-слоя: роль, состояние, типизированная ошибка,
/// короткая форма fingerprint peer, health, correlation id, telemetry-агрегаты и локальная
/// тревога Parent. Не содержит аудиоданных, полного fingerprint, секретов и платформенных типов;
/// коллекций нет, поэтому defensive copy не требуется (все вложенные значения immutable).
/// </summary>
public sealed record MediaSessionSnapshot
{
    private const int ShortFingerprintLength = 8;

    /// <summary>Создаёт снимок media-сеанса.</summary>
    /// <param name="role">Роль локального устройства: Child или Parent.</param>
    /// <param name="state">Состояние media-сеанса.</param>
    /// <param name="error">Типизированная ошибка; обязательна для <see cref="MediaSessionState.Failed"/> и запрещена для остальных состояний.</param>
    /// <param name="peerFingerprintShort">Первые 8 hex-символов fingerprint peer либо null, если identity неизвестна.</param>
    /// <param name="health">Health-снимок control/media/capture/playback либо null до запуска.</param>
    /// <param name="sessionId">Correlation identifier сеанса либо null до первого запуска.</param>
    /// <param name="telemetry">Telemetry-агрегаты сеанса либо null, если телеметрия недоступна.</param>
    /// <param name="parentAlarmActive">
    /// Локальная тревога Parent активна; true допустим только для роли Parent.
    /// </param>
    /// <param name="audioLevelPercent">
    /// Сглаженный индикатор уровня звука Parent в процентах (0..100); 0 — тишина.
    /// </param>
    /// <param name="cryAiDiagnostics">
    /// Диагностика ИИ плача Parent либо null, если данных ещё нет; для роли Child запрещена.
    /// </param>
    /// <param name="attentionActive">
    /// Объединённый attention Parent (DSP и ИИ плача); true допустим только для роли Parent.
    /// </param>
    /// <param name="peerConfirmedSettings">
    /// Снимок настроек, подтверждённый Child-ом (SettingsAck); для роли Child запрещён.
    /// </param>
    /// <param name="childCryActive">ИИ-гейт плача Child активен; true допустим только для Parent.</param>
    /// <param name="childCryConfirmed">Плач Child подтверждён; true допустим только для Parent.</param>
    /// <param name="childCryStateReceived">Получено ли хотя бы одно сообщение CryState от Child; допустимо только для Parent.</param>
    /// <param name="childCryStatus">
    /// Статус ИИ плача Child для индикации на Child; допустим только для роли Child.
    /// </param>
    /// <param name="childAppliedSettings">
    /// Принятые Child-ом настройки определения звука; допустимы только для роли Child.
    /// </param>
    /// <param name="childTransmitGateOpen">
    /// Гейт передачи Child открыт (передача по плачу); true допустим только для роли Child.
    /// </param>
    /// <exception cref="ArgumentException">
    /// Некорректная роль, ошибка не по состоянию, неверный формат fingerprint, тревога Parent,
    /// диагностика ИИ плача, Parent-only поля у Child или Child-only поля у Parent.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">Уровень звука вне диапазона 0..100.</exception>
    /// <exception cref="ArgumentNullException">Для состояния Failed не передана ошибка.</exception>
    public MediaSessionSnapshot(
        DeviceRole role,
        MediaSessionState state,
        Error? error = null,
        string? peerFingerprintShort = null,
        SessionHealth? health = null,
        string? sessionId = null,
        MediaSessionTelemetry? telemetry = null,
        bool parentAlarmActive = false,
        int audioLevelPercent = 0,
        CryAiDiagnostics? cryAiDiagnostics = null,
        bool attentionActive = false,
        AudioDetectionSettingsSnapshot? peerConfirmedSettings = null,
        bool childCryActive = false,
        bool childCryConfirmed = false,
        CryAiDiagnosticsState? childCryStatus = null,
        AudioDetectionSettingsSnapshot? childAppliedSettings = null,
        bool childTransmitGateOpen = false,
        bool childCryStateReceived = false)
    {
        if (role is not (DeviceRole.Child or DeviceRole.Parent))
        {
            throw new ArgumentException("Media-сеанс требует роль Child или Parent.", nameof(role));
        }

        if (state is MediaSessionState.Failed)
        {
            ArgumentNullException.ThrowIfNull(error, nameof(error));
        }
        else if (error is not null)
        {
            throw new ArgumentException("Error допустим только для состояния Failed.", nameof(error));
        }

        if (peerFingerprintShort is not null)
        {
            if (peerFingerprintShort.Length != ShortFingerprintLength
                || !peerFingerprintShort.All(char.IsAsciiHexDigitLower))
            {
                throw new ArgumentException(
                    "Короткий fingerprint peer должен состоять из 8 hex-символов в нижнем регистре.",
                    nameof(peerFingerprintShort));
            }
        }

        if (sessionId is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        }

        if (parentAlarmActive && role is not DeviceRole.Parent)
        {
            throw new ArgumentException(
                "ParentAlarmActive допустим только для роли Parent.",
                nameof(parentAlarmActive));
        }

        if (audioLevelPercent is < 0 or > 100)
        {
            throw new ArgumentOutOfRangeException(
                nameof(audioLevelPercent),
                audioLevelPercent,
                "Уровень звука должен быть в диапазоне 0..100.");
        }

        if (cryAiDiagnostics is not null && role is not DeviceRole.Parent)
        {
            throw new ArgumentException(
                "Диагностика ИИ плача допустима только для роли Parent.",
                nameof(cryAiDiagnostics));
        }

        if (attentionActive && role is not DeviceRole.Parent)
        {
            throw new ArgumentException(
                "AttentionActive допустим только для роли Parent.",
                nameof(attentionActive));
        }

        if (peerConfirmedSettings is not null && role is not DeviceRole.Parent)
        {
            throw new ArgumentException(
                "Подтверждённые настройки Child допустимы только для роли Parent.",
                nameof(peerConfirmedSettings));
        }

        if (childCryActive && role is not DeviceRole.Parent)
        {
            throw new ArgumentException(
                "Состояние ИИ плача Child допустимо только для роли Parent.",
                nameof(childCryActive));
        }

        if (childCryConfirmed && role is not DeviceRole.Parent)
        {
            throw new ArgumentException(
                "Подтверждение плача Child допустимо только для роли Parent.",
                nameof(childCryConfirmed));
        }

        if (childCryStateReceived && role is not DeviceRole.Parent)
        {
            throw new ArgumentException(
                "Признак получения CryState Child допустим только для роли Parent.",
                nameof(childCryStateReceived));
        }

        if (childCryStatus is not null && role is not DeviceRole.Child)
        {
            throw new ArgumentException(
                "Статус ИИ плача Child допустим только для роли Child.",
                nameof(childCryStatus));
        }

        if (childAppliedSettings is not null && role is not DeviceRole.Child)
        {
            throw new ArgumentException(
                "Принятые настройки Child допустимы только для роли Child.",
                nameof(childAppliedSettings));
        }

        if (childTransmitGateOpen && role is not DeviceRole.Child)
        {
            throw new ArgumentException(
                "Состояние гейта передачи Child допустимо только для роли Child.",
                nameof(childTransmitGateOpen));
        }

        Role = role;
        State = state;
        Error = error;
        PeerFingerprintShort = peerFingerprintShort;
        Health = health;
        SessionId = sessionId;
        Telemetry = telemetry;
        ParentAlarmActive = parentAlarmActive;
        AudioLevelPercent = audioLevelPercent;
        CryAiDiagnostics = cryAiDiagnostics;
        AttentionActive = attentionActive;
        PeerConfirmedSettings = peerConfirmedSettings;
        ChildCryActive = childCryActive;
        ChildCryConfirmed = childCryConfirmed;
        ChildCryStatus = childCryStatus;
        ChildAppliedSettings = childAppliedSettings;
        ChildTransmitGateOpen = childTransmitGateOpen;
        ChildCryStateReceived = childCryStateReceived;
    }

    /// <summary>Роль локального устройства.</summary>
    public DeviceRole Role { get; }

    /// <summary>Состояние media-сеанса.</summary>
    public MediaSessionState State { get; }

    /// <summary>Типизированная ошибка для состояния Failed; null в остальных случаях.</summary>
    public Error? Error { get; }

    /// <summary>Первые 8 hex-символов fingerprint peer для отображения; полный fingerprint не раскрывается.</summary>
    public string? PeerFingerprintShort { get; }

    /// <summary>Health-снимок (control/media/capture/playback); null до запуска сеанса.</summary>
    public SessionHealth? Health { get; }

    /// <summary>Correlation identifier сеанса; null до первого запуска.</summary>
    public string? SessionId { get; }

    /// <summary>Telemetry-агрегаты сеанса; null, если снимок создан без телеметрии.</summary>
    public MediaSessionTelemetry? Telemetry { get; }

    /// <summary>
    /// Локальная тревога Parent активна: peer не отвечает дольше порога или сеанс завершился
    /// ошибкой. Для роли Child всегда false.
    /// </summary>
    public bool ParentAlarmActive { get; }

    /// <summary>
    /// Сглаженный индикатор уровня звука в процентах (0..100): для Parent — уровень
    /// принимаемого звука, для Child — локальный уровень захваченного PCM (D8). Конструктор
    /// валидирует диапазон 0..100; значение заполняется координатором для обеих ролей.
    /// </summary>
    public int AudioLevelPercent { get; }

    /// <summary>
    /// Диагностика ИИ плача Parent (состояние гейта, вероятность последнего инференса,
    /// подтверждение политикой); null — данных ещё нет либо снимок не относится к Parent.
    /// </summary>
    public CryAiDiagnostics? CryAiDiagnostics { get; }

    /// <summary>
    /// Объединённый attention Parent (DSP-порог и подтверждение ИИ плача Parent/Child).
    /// Для роли Child всегда false.
    /// </summary>
    public bool AttentionActive { get; }

    /// <summary>
    /// Снимок настроек, подтверждённый Child-ом (SettingsAck); null — подтверждения ещё нет
    /// либо снимок не относится к Parent.
    /// </summary>
    public AudioDetectionSettingsSnapshot? PeerConfirmedSettings { get; }

    /// <summary>ИИ-гейт плача Child активен (по CryState от Child); для Child всегда false.</summary>
    public bool ChildCryActive { get; }

    /// <summary>Плач Child подтверждён (по CryState от Child); для Child всегда false.</summary>
    public bool ChildCryConfirmed { get; }

    /// <summary>
    /// Получено ли хотя бы одно сообщение CryState от Child; false — данных ещё нет (для UI «н/д»).
    /// Для роли Child всегда false.
    /// </summary>
    public bool ChildCryStateReceived { get; }

    /// <summary>
    /// Статус ИИ плача Child для индикации на Child (Активен / Окно не набрано / Недоступен /
    /// Выключен); null — данных ещё нет либо снимок не относится к Child.
    /// </summary>
    public CryAiDiagnosticsState? ChildCryStatus { get; }

    /// <summary>
    /// Снимок настроек, фактически принятых Child-ом; null — настроек ещё нет либо снимок
    /// не относится к Child.
    /// </summary>
    public AudioDetectionSettingsSnapshot? ChildAppliedSettings { get; }

    /// <summary>
    /// Гейт передачи Child открыт (передача идёт по подтверждённому плачу); для Parent всегда false.
    /// </summary>
    public bool ChildTransmitGateOpen { get; }

    /// <summary>Сеанс активен (запуск, работа или остановка).</summary>
    public bool IsRunning => State is MediaSessionState.Starting or MediaSessionState.Advertising
        or MediaSessionState.Discovering or MediaSessionState.Connecting or MediaSessionState.Connected
        or MediaSessionState.MediaFlowing or MediaSessionState.Degraded or MediaSessionState.Reconnecting
        or MediaSessionState.Stopping;

    /// <summary>Терминальное состояние (Stopped или Failed).</summary>
    public bool IsTerminal => State is MediaSessionState.Stopped or MediaSessionState.Failed;
}
