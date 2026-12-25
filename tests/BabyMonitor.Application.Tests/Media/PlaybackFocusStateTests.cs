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

        var end = state.EndAttention();

        Assert.False(state.DuckActive);
        Assert.False(end.AbandonFocus);
        Assert.True(end.ResumeOutput);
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

    [Fact]
    public void EndAttention_при_активном_звонке_не_разрешает_возобновление()
    {
        var state = new PlaybackFocusState();
        state.BeginAttention();
        state.OnAttentionFocusGranted();
        state.UpdateCallState(true);

        var end = state.EndAttention();

        Assert.True(end.AbandonFocus);
        Assert.False(end.ResumeOutput);
        Assert.True(state.CallPaused);
        Assert.False(state.CanOutput);
        Assert.False(state.AttentionDesired);
        Assert.False(state.AttentionActive);
        Assert.False(state.DuckActive);
    }

    [Fact]
    public void EndAttention_сбрасывает_duck_и_attention_но_сохраняет_внешние_паузы()
    {
        var state = new PlaybackFocusState();
        state.BeginAttention();
        state.OnAttentionFocusGranted();
        state.OnLossTransientCanDuck();
        state.OnFocusLost();
        state.UpdateCallState(true);

        var end = state.EndAttention();

        Assert.False(end.ResumeOutput);
        Assert.False(state.AttentionDesired);
        Assert.False(state.AttentionActive);
        Assert.False(state.DuckActive);
        Assert.True(state.FocusLost);
        Assert.True(state.CallPaused);
        Assert.False(state.CanOutput);
    }

    [Fact]
    public void OnFocusLost_снимает_AttentionActive_но_сохраняет_желание_attention()
    {
        var state = new PlaybackFocusState();
        state.BeginAttention();
        state.OnAttentionFocusGranted();

        state.OnFocusLost();

        Assert.True(state.FocusLost);
        Assert.False(state.CanOutput);
        Assert.False(state.AttentionActive);
        Assert.True(state.AttentionDesired);
    }

    [Fact]
    public void OnFocusGained_снимает_focusLost_и_duck_но_не_снимает_паузу_звонка()
    {
        var state = new PlaybackFocusState();
        state.UpdateCallState(true);
        state.OnFocusLost();
        state.OnLossTransientCanDuck();

        state.OnFocusGained();

        Assert.False(state.FocusLost);
        Assert.False(state.DuckActive);
        Assert.True(state.CallPaused);
        Assert.False(state.CanOutput);
    }

    [Fact]
    public void OnFocusGained_не_восстанавливает_AttentionActive_после_потери()
    {
        var state = new PlaybackFocusState();
        state.BeginAttention();
        state.OnAttentionFocusGranted();
        state.OnFocusLost();

        state.OnFocusGained();

        Assert.False(state.AttentionActive);
        Assert.True(state.AttentionDesired);
        Assert.False(state.FocusLost);
        Assert.True(state.CanOutput);
    }

    [Fact]
    public void OnAttentionFocusGranted_снимает_focusLost_но_не_снимает_паузу_звонка()
    {
        var state = new PlaybackFocusState();
        state.UpdateCallState(true);
        state.OnFocusLost();

        state.OnAttentionFocusGranted();

        Assert.True(state.AttentionActive);
        Assert.False(state.FocusLost);
        Assert.True(state.CallPaused);
        Assert.False(state.CanOutput);
    }

    [Fact]
    public void Окончание_звонка_сбрасывает_AttentionActive_но_сохраняет_желание_attention()
    {
        var state = new PlaybackFocusState();
        state.BeginAttention();
        state.OnAttentionFocusGranted();
        state.UpdateCallState(true);

        Assert.True(state.UpdateCallState(false));
        Assert.True(state.AttentionDesired);
        Assert.False(state.AttentionActive);
        Assert.True(state.CanOutput);
    }

    [Fact]
    public void После_окончания_звонка_EndAttention_всё_равно_просит_abandon_удержанного_focus()
    {
        var state = new PlaybackFocusState();
        state.BeginAttention();
        state.OnAttentionFocusGranted();
        state.UpdateCallState(true);

        Assert.True(state.UpdateCallState(false));
        var end = state.EndAttention();

        Assert.True(end.AbandonFocus);
        Assert.True(end.ResumeOutput);
        Assert.False(state.AttentionDesired);
        Assert.False(state.AttentionActive);
    }

    [Fact]
    public void EndAttention_без_grant_и_после_Reset_не_просит_abandon()
    {
        var noGrant = new PlaybackFocusState();
        noGrant.BeginAttention();
        Assert.False(noGrant.EndAttention().AbandonFocus);

        var reset = new PlaybackFocusState();
        reset.BeginAttention();
        reset.OnAttentionFocusGranted();
        reset.Reset();
        var end = reset.EndAttention();

        Assert.False(end.AbandonFocus);
        Assert.True(end.ResumeOutput);
    }

    [Fact]
    public void UpdateCallState_false_без_активного_звонка_не_сбрасывает_внешний_focusLost()
    {
        var state = new PlaybackFocusState();
        state.OnFocusLost();

        var callEnded = state.UpdateCallState(false);

        Assert.False(callEnded);
        Assert.True(state.FocusLost);
        Assert.False(state.CanOutput);
    }

    [Fact]
    public void Reset_сбрасывает_все_флаги_и_возвращает_вывод()
    {
        var state = new PlaybackFocusState();
        state.BeginAttention();
        state.OnAttentionFocusGranted();
        state.OnLossTransientCanDuck();
        state.UpdateCallState(true);
        state.OnFocusLost();

        state.Reset();

        Assert.False(state.AttentionDesired);
        Assert.False(state.AttentionActive);
        Assert.False(state.DuckActive);
        Assert.False(state.FocusLost);
        Assert.False(state.CallPaused);
        Assert.True(state.CanOutput);
        var end = state.EndAttention();
        Assert.False(end.AbandonFocus);
        Assert.True(end.ResumeOutput);
        Assert.False(state.DuckActive);
    }

    [Fact]
    public void LossTransientCanDuck_не_блокирует_вывод()
    {
        var state = new PlaybackFocusState();

        state.OnLossTransientCanDuck();

        Assert.True(state.DuckActive);
        Assert.True(state.CanOutput);
    }

    [Fact]
    public void EndAttention_идемпотентен_и_повторно_не_просит_abandon()
    {
        var state = new PlaybackFocusState();
        state.BeginAttention();
        state.OnAttentionFocusGranted();

        var first = state.EndAttention();
        var second = state.EndAttention();

        Assert.True(first.AbandonFocus);
        Assert.True(first.ResumeOutput);
        Assert.False(second.AbandonFocus);
        Assert.True(second.ResumeOutput);
        Assert.False(state.AttentionDesired);
        Assert.False(state.AttentionActive);
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    public void CanOutput_ложен_при_потере_фокуса_или_звонке(bool focusLost, bool inCall, bool expected)
    {
        var state = new PlaybackFocusState();
        if (focusLost)
        {
            state.OnFocusLost();
        }

        state.UpdateCallState(inCall);

        Assert.Equal(expected, state.CanOutput);
    }
}
