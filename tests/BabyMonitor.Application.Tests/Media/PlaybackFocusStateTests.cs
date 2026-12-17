using BabyMonitor.Application.Media;

namespace BabyMonitor.Application.Tests.Media;

public sealed class PlaybackFocusStateTests
{
    [Fact]
    public void После_внешнего_Loss_EndAttention_не_снимает_фокусную_паузу()
    {
        var state = new PlaybackFocusState();
        state.BeginAttention();
        state.OnAttentionFocusGranted();
        state.OnFocusLost();

        var end = state.EndAttention();

        Assert.False(end.ResumeOutput);
        Assert.True(state.FocusLost);
        Assert.False(state.CanOutput);
    }

    [Fact]
    public void После_Gain_EndAttention_разрешает_возобновление()
    {
        var state = new PlaybackFocusState();
        state.BeginAttention();
        state.OnAttentionFocusGranted();
        state.OnFocusLost();
        state.OnFocusGained();

        var end = state.EndAttention();

        Assert.True(end.ResumeOutput);
        Assert.False(state.FocusLost);
    }

    [Fact]
    public void LossTransientCanDuck_поднимает_duck_и_EndAttention_его_сбрасывает()
    {
        var state = new PlaybackFocusState();
        state.OnLossTransientCanDuck();
        Assert.True(state.DuckActive);

        state.EndAttention();

        Assert.False(state.DuckActive);
    }

    [Fact]
    public void Окончание_звонка_снимает_focusLost()
    {
        var state = new PlaybackFocusState();
        Assert.False(state.UpdateCallState(true));
        Assert.True(state.CallPaused);
        state.OnFocusLost();
        Assert.True(state.FocusLost);

        Assert.True(state.UpdateCallState(false));
        Assert.False(state.CallPaused);
        Assert.False(state.FocusLost);
    }

    [Fact]
    public void EndAttention_с_активным_focus_просит_abandon_и_возобновление()
    {
        var state = new PlaybackFocusState();
        state.BeginAttention();
        state.OnAttentionFocusGranted();

        var end = state.EndAttention();

        Assert.True(end.AbandonFocus);
        Assert.True(end.ResumeOutput);
        Assert.False(state.AttentionDesired);
        Assert.False(state.AttentionActive);
    }
}
