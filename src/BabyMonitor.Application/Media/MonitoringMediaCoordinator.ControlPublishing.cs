using BabyMonitor.Application.Abstractions.Audio;
using BabyMonitor.Domain.Devices;

namespace BabyMonitor.Application.Media;

public sealed partial class MonitoringMediaCoordinator
{
    /// <summary>
    /// Записывает подтверждённый Child-ом снимок настроек (SettingsAck) и пытается сразу
    /// опубликовать снимок; если гейт занят, поле попадёт в следующую живущую публикацию.
    /// </summary>
    private void UpdatePeerConfirmedSettings(AudioDetectionSettingsSnapshot settings)
    {
        lock (_sync)
        {
            if (_disposed
                || _stopRequested
                || _session is null
                || _snapshot is not { IsTerminal: false })
            {
                return;
            }

            _peerConfirmedSettings = settings;
            _controlStateVersion++;
        }

        TryPublishControlStateSnapshot();
    }

    /// <summary>
    /// Записывает состояние ИИ-детектора плача Child (CryState) и пытается сразу опубликовать
    /// снимок; при занятом гейте поле попадёт в следующую публикацию.
    /// </summary>
    private void UpdateChildCryState(CrySignal signal)
    {
        lock (_sync)
        {
            if (_disposed
                || _stopRequested
                || _session is null
                || _snapshot is not { IsTerminal: false })
            {
                return;
            }

            _childCryActive = signal.Active;
            _childCryConfirmed = signal.Confirmed;
            _childCryStateReceived = true;
            _lastChildCryStateAt = _timeProvider.GetUtcNow();
            _controlStateVersion++;
        }

        TryPublishControlStateSnapshot();
    }

    /// <summary>
    /// Записывает принятый Child-ом снимок настроек и публикует обновление снимка. Вызывается
    /// до фактического применения процессору в медиа-цикле, чтобы индикация Child и сравнение
    /// настроек были актуальны сразу после получения Settings.
    /// </summary>
    private void UpdateChildAppliedSettings(AudioDetectionSettingsSnapshot settings)
    {
        lock (_sync)
        {
            if (_disposed
                || _stopRequested
                || _role is not DeviceRole.Child
                || _session is null
                || _snapshot is not { IsTerminal: false })
            {
                return;
            }

            var changed = !Equals(_childAppliedSettings, settings);
            _childAppliedSettings = settings;
            if (_childCryStatus is null)
            {
                // Начальная оценка статуса до первого тика медиа-цикла, чтобы индикация не
                // оставалась пустой между получением Settings и стартом обработки кадров.
                _childCryStatus = !settings.CryAiEnabled
                    ? CryAiDiagnosticsState.Off
                    : _cryClassifier is null || !_cryClassifier.IsAvailable
                        ? CryAiDiagnosticsState.Unavailable
                        : CryAiDiagnosticsState.WarmingUp;
                changed = true;
            }

            if (changed)
            {
                _controlStateVersion++;
            }
            else
            {
                return;
            }
        }

        TryPublishControlStateSnapshot();
    }

    /// <summary>
    /// Записывает Child-видимые состояния ИИ плача и гейта передачи и публикует снимок при
    /// изменении. Вызывается из медиа-цикла Child после обработки кадра/смены настроек.
    /// </summary>
    private void UpdateChildTransmitControlState(CryAiDiagnosticsState status, bool gateOpen)
    {
        lock (_sync)
        {
            if (_disposed
                || _stopRequested
                || _role is not DeviceRole.Child
                || _session is null
                || _snapshot is not { IsTerminal: false })
            {
                return;
            }

            if (_childCryStatus == status && _childTransmitGateOpen == gateOpen)
            {
                return;
            }

            _childCryStatus = status;
            _childTransmitGateOpen = gateOpen;
            _controlStateVersion++;
        }

        TryPublishControlStateSnapshot();
    }

    /// <summary>
    /// Статус ИИ плача Child по настройкам и текущему детектору: выключенный тумблер даёт Off,
    /// отсутствующий/недоступный классификатор — Unavailable, неполное окно — WarmingUp, иначе
    /// Active.
    /// </summary>
    private static CryAiDiagnosticsState DetermineChildCryState(
        CryDetector? cryDetector,
        AudioDetectionSettingsSnapshot settings)
    {
        if (!settings.CryAiEnabled)
        {
            return CryAiDiagnosticsState.Off;
        }

        if (cryDetector is null || !cryDetector.IsAvailable)
        {
            return CryAiDiagnosticsState.Unavailable;
        }

        return cryDetector.IsReady
            ? CryAiDiagnosticsState.Active
            : CryAiDiagnosticsState.WarmingUp;
    }

    private void TryPublishControlStateSnapshot()
    {
        if (!_terminalPublicationGate.Wait(0))
        {
            return;
        }

        MediaSessionSnapshot? snapshot = null;
        SnapshotDispatcher? handler = null;
        try
        {
            lock (_sync)
            {
                if (_disposed
                    || _stopRequested
                    || _session is null
                    || _snapshot is not { } current
                    || current.IsTerminal)
                {
                    return;
                }

                snapshot = CreateSnapshotLocked(current.State, current.Error);
                _snapshot = snapshot;
                _publishedControlStateVersion = _controlStateVersion;
                handler = CaptureSnapshotDispatcher();
            }
        }
        finally
        {
            _terminalPublicationGate.Release();
        }

        if (snapshot is not null && IsCurrentLiveSnapshot(snapshot))
        {
            handler?.Invoke(this, snapshot);
        }
    }

    /// <summary>
    /// Отмечает локальную ожидаемую паузу передачи Child (гейт закрыт активным ИИ плача при
    /// свежих кадрах capture): watch фиксирует свежесть по последнему обработанному кадру.
    /// </summary>
    private void UpdateChildTransmitPauseState(bool paused)
    {
        lock (_sync)
        {
            _childTransmitPaused = paused;
            _lastChildTransmitPausedAt = paused ? _timeProvider.GetUtcNow() : null;
        }
    }

    private void SetAttentionActive(bool active)
    {
        lock (_sync)
        {
            if (_attentionActive == active)
            {
                return;
            }

            _attentionActive = active;
            _controlStateVersion++;
        }
    }

    private bool IsPeerSettingsConfirmed(AudioDetectionSettingsSnapshot settings)
    {
        lock (_sync)
        {
            return _peerConfirmedSettings == settings;
        }
    }

    /// <summary>
    /// Текущие поля снимка настроек Parent → Child: пресет из порога детектора (или Normal по
    /// умолчанию), автокалибровка из настроек (по умолчанию включена) и тумблер ИИ плача.
    /// </summary>
    private void GetCurrentSettingsFields(
        out AudioSensitivityPreset preset,
        out bool autoCalibrate,
        out bool cryAiEnabled)
    {
        if (_detectionSettings is null)
        {
            preset = AudioSensitivityPreset.Normal;
            autoCalibrate = true;
        }
        else
        {
            var options = _detectionSettings.Current;
            preset = AudioSensitivityPresets.FromLoudThresholdDb(options.LoudThresholdDb);
            autoCalibrate = options.AutoCalibrate;
        }

        cryAiEnabled = _crySettings?.CryAiEnabled ?? true;
    }
}
