using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Domain.Tests.Sessions;

/// <summary>Инварианты SessionHealth: «transport connected» не равен «пользователь слышит звук».</summary>
public sealed class SessionHealthTests
{
    [Fact]
    public void IsUserHearingAudio_только_при_connected_control_flowing_media_и_playback()
    {
        Assert.False(new SessionHealth(SessionChannelState.Connected, AudioFlowState.Inactive, captureActive: false, playbackActive: true).IsUserHearingAudio);
        Assert.False(new SessionHealth(SessionChannelState.Degraded, AudioFlowState.Flowing, captureActive: false, playbackActive: true).IsUserHearingAudio);
        Assert.False(new SessionHealth(SessionChannelState.Connected, AudioFlowState.Flowing, captureActive: true, playbackActive: false).IsUserHearingAudio);
        Assert.True(new SessionHealth(SessionChannelState.Connected, AudioFlowState.Flowing, captureActive: false, playbackActive: true).IsUserHearingAudio);
    }

    [Fact]
    public void Initial_снимок_не_утверждает_звук()
    {
        Assert.Equal(SessionChannelState.Unknown, SessionHealth.Initial.Control);
        Assert.Equal(AudioFlowState.Inactive, SessionHealth.Initial.Media);
        Assert.False(SessionHealth.Initial.IsUserHearingAudio);
    }
}
