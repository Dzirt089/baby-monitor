using BabyMonitor.Application.Media;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// Контракт гейта передачи по плачу Child: при выключенном ИИ или недоступном классификаторе
/// передача всегда открыта (безопасный fallback); при включённом и доступном ИИ гейт открыт
/// только после Confirmed и удерживается <c>holdDuration</c> после последнего Confirmed.
/// </summary>
public sealed class CryTransmitGateTests
{
    private static readonly TimeSpan Hold = TimeSpan.FromSeconds(10);

    private static CrySignal ActiveNotConfirmed => new(Active: true, Confirmed: false);

    private static CrySignal Confirmed => new(Active: true, Confirmed: true);

    [Fact]
    public void При_выключенном_ИИ_передача_всегда_открыта_даже_до_подтверждения()
    {
        var time = new ManualTimeProvider();
        var gate = new CryTransmitGate(time, Hold);

        Assert.True(gate.Update(ActiveNotConfirmed, cryAiEnabled: false, classifierAvailable: true));
        Assert.True(gate.IsOpen);
        Assert.True(gate.Update(new CrySignal(false, false), cryAiEnabled: false, classifierAvailable: false));
        Assert.True(gate.IsOpen);

        time.Advance(TimeSpan.FromHours(1));

        Assert.True(gate.Update(ActiveNotConfirmed, cryAiEnabled: false, classifierAvailable: true));
    }

    [Fact]
    public void При_недоступном_классификаторе_передача_всегда_открыта()
    {
        var time = new ManualTimeProvider();
        var gate = new CryTransmitGate(time, Hold);

        Assert.True(gate.Update(ActiveNotConfirmed, cryAiEnabled: true, classifierAvailable: false));
        Assert.True(gate.IsOpen);
        Assert.True(gate.Update(new CrySignal(false, false), cryAiEnabled: true, classifierAvailable: false));
    }

    [Fact]
    public void До_первого_подтверждения_при_включённом_и_доступном_ИИ_гейт_закрыт()
    {
        var time = new ManualTimeProvider();
        var gate = new CryTransmitGate(time, Hold);

        Assert.False(gate.Update(ActiveNotConfirmed, cryAiEnabled: true, classifierAvailable: true));
        Assert.False(gate.IsOpen);
        Assert.False(gate.Update(new CrySignal(false, false), cryAiEnabled: true, classifierAvailable: true));
        Assert.False(gate.IsOpen);
    }

    [Fact]
    public void Подтверждённый_плач_открывает_гейт()
    {
        var time = new ManualTimeProvider();
        var gate = new CryTransmitGate(time, Hold);
        Assert.False(gate.Update(ActiveNotConfirmed, cryAiEnabled: true, classifierAvailable: true));

        Assert.True(gate.Update(Confirmed, cryAiEnabled: true, classifierAvailable: true));
        Assert.True(gate.IsOpen);
    }

    [Fact]
    public void После_подтверждения_гейт_открыт_пока_прошло_меньше_hold_и_закрывается_на_границе()
    {
        var time = new ManualTimeProvider();
        var gate = new CryTransmitGate(time, Hold);
        Assert.True(gate.Update(Confirmed, cryAiEnabled: true, classifierAvailable: true));

        time.Advance(Hold - TimeSpan.FromMilliseconds(1));
        Assert.True(gate.Update(ActiveNotConfirmed, cryAiEnabled: true, classifierAvailable: true));
        Assert.True(gate.IsOpen);

        time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.False(gate.Update(ActiveNotConfirmed, cryAiEnabled: true, classifierAvailable: true));
        Assert.False(gate.IsOpen);
    }

    [Fact]
    public void После_истечения_hold_гейт_остаётся_закрытым()
    {
        var time = new ManualTimeProvider();
        var gate = new CryTransmitGate(time, Hold);
        Assert.True(gate.Update(Confirmed, cryAiEnabled: true, classifierAvailable: true));

        time.Advance(Hold + TimeSpan.FromSeconds(5));
        Assert.False(gate.Update(ActiveNotConfirmed, cryAiEnabled: true, classifierAvailable: true));
        time.Advance(TimeSpan.FromSeconds(5));
        Assert.False(gate.Update(ActiveNotConfirmed, cryAiEnabled: true, classifierAvailable: true));
    }

    [Fact]
    public void Повторный_Confirmed_продлевает_удержание_от_нового_момента()
    {
        var time = new ManualTimeProvider();
        var gate = new CryTransmitGate(time, Hold);
        Assert.True(gate.Update(Confirmed, cryAiEnabled: true, classifierAvailable: true));

        time.Advance(TimeSpan.FromSeconds(8));
        Assert.True(gate.Update(Confirmed, cryAiEnabled: true, classifierAvailable: true));

        time.Advance(TimeSpan.FromSeconds(8));
        Assert.True(gate.Update(ActiveNotConfirmed, cryAiEnabled: true, classifierAvailable: true));

        time.Advance(TimeSpan.FromSeconds(2));
        Assert.False(gate.Update(ActiveNotConfirmed, cryAiEnabled: true, classifierAvailable: true));
    }

    [Fact]
    public void После_повторного_включения_ИИ_гейт_снова_закрыт_до_нового_подтверждения()
    {
        var time = new ManualTimeProvider();
        var gate = new CryTransmitGate(time, Hold);
        Assert.True(gate.Update(Confirmed, cryAiEnabled: true, classifierAvailable: true));
        Assert.True(gate.IsOpen);

        // Выключение ИИ — fallback: передача открыта.
        Assert.True(gate.Update(ActiveNotConfirmed, cryAiEnabled: false, classifierAvailable: true));

        // Повторное включение ИИ: история подтверждения не должна оставлять гейт открытым.
        Assert.False(gate.Update(ActiveNotConfirmed, cryAiEnabled: true, classifierAvailable: true));
        Assert.False(gate.IsOpen);

        // Новый Confirmed снова открывает.
        Assert.True(gate.Update(Confirmed, cryAiEnabled: true, classifierAvailable: true));
        Assert.True(gate.IsOpen);
    }

    [Fact]
    public void Временная_недоступность_классификатора_открывает_гейт_а_возврат_снова_закрывает()
    {
        var time = new ManualTimeProvider();
        var gate = new CryTransmitGate(time, Hold);
        Assert.False(gate.Update(ActiveNotConfirmed, cryAiEnabled: true, classifierAvailable: true));

        Assert.True(gate.Update(ActiveNotConfirmed, cryAiEnabled: true, classifierAvailable: false));
        Assert.False(gate.Update(ActiveNotConfirmed, cryAiEnabled: true, classifierAvailable: true));
    }

    [Fact]
    public void Конструктор_отклоняет_null_TimeProvider()
    {
        Assert.Throws<ArgumentNullException>(() => new CryTransmitGate(null!, Hold));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Конструктор_отклоняет_неположительный_hold_миллисекунд(int holdMilliseconds)
    {
        var time = new ManualTimeProvider();

        Assert.Throws<ArgumentOutOfRangeException>(
            () => new CryTransmitGate(time, TimeSpan.FromMilliseconds(holdMilliseconds)));
    }
}
