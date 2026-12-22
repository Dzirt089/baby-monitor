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
            _controlStateVersion++;
        }

        TryPublishControlStateSnapshot();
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
