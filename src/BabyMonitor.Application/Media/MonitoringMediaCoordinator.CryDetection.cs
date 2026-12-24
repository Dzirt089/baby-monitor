using System.Threading.Channels;
using BabyMonitor.Application.Abstractions.Audio;
using BabyMonitor.Application.Abstractions.Realtime;
using BabyMonitor.Application.Monitoring;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Media;

public sealed partial class MonitoringMediaCoordinator
{
    private CryDetector? CreateCryDetector()
    {
        if (_cryClassifier is null || _role is not DeviceRole.Parent)
        {
            return null;
        }

        return new CryDetector(
            _cryClassifier,
            _crySettings ?? AlwaysEnabledCryDetectionSettings.Instance,
            CurrentSensitivityPreset,
            _timeProvider);
    }

    private CryDetector? CreateChildCryDetector(ChildRuntimeSettings settings)
    {
        if (_cryClassifier is null)
        {
            return null;
        }

        return new CryDetector(
            _cryClassifier,
            settings,
            () => settings.Current.Sensitivity,
            _timeProvider);
    }

    private AudioSensitivityPreset CurrentSensitivityPreset()
    {
        var loudThresholdDb = _detectionSettings?.Current.LoudThresholdDb
            ?? AudioLevelOptions.DefaultLoudThresholdDb;
        return AudioSensitivityPresets.FromLoudThresholdDb(loudThresholdDb);
    }

}
