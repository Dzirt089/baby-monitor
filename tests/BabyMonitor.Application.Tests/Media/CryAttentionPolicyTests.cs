using BabyMonitor.Application.Media;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// Тесты политики подтверждения плача: гистерезис enter/exit, подтверждение несколькими
/// инференсами подряд, смена порогов на лету, сброс и устойчивость к NaN.
/// </summary>
public sealed class CryAttentionPolicyTests
{
    [Fact]
    public void Один_высокий_кадр_не_активирует_политику()
    {
        var policy = new CryAttentionPolicy(0.55, 0.35, confirmations: 2);

        Assert.False(policy.Observe(0.9f));
        Assert.False(policy.IsActive);
    }

    [Fact]
    public void Вход_только_после_двух_подтверждений_подряд()
    {
        var policy = new CryAttentionPolicy(0.55, 0.35, confirmations: 2);

        Assert.False(policy.Observe(0.6f));
        Assert.False(policy.Observe(0.54f));
        Assert.False(policy.IsActive);

        Assert.False(policy.Observe(0.6f));
        Assert.True(policy.Observe(0.9f));
        Assert.True(policy.IsActive);
    }

    [Fact]
    public void Сброс_подтверждения_при_низкой_вероятности_между_высокими()
    {
        var policy = new CryAttentionPolicy(0.55, 0.35, confirmations: 2);

        Assert.False(policy.Observe(0.9f));
        Assert.False(policy.Observe(0.1f));
        Assert.False(policy.Observe(0.9f));
        Assert.False(policy.IsActive);
        Assert.True(policy.Observe(0.9f));
    }

    [Fact]
    public void Выход_только_при_вероятности_ниже_exit()
    {
        var policy = new CryAttentionPolicy(0.55, 0.35, confirmations: 2);
        Assert.False(policy.Observe(0.9f));
        Assert.True(policy.Observe(0.9f));

        Assert.True(policy.Observe(0.35f));
        Assert.True(policy.IsActive);

        Assert.False(policy.Observe(0.34f));
        Assert.False(policy.IsActive);
    }

    [Fact]
    public void Промежуточная_вероятность_удерживает_политику()
    {
        var policy = new CryAttentionPolicy(0.55, 0.35, confirmations: 2);
        Assert.False(policy.Observe(0.8f));
        Assert.True(policy.Observe(0.8f));

        for (var index = 0; index < 5; index++)
        {
            Assert.True(policy.Observe(0.45f));
        }

        Assert.True(policy.IsActive);
    }

    [Fact]
    public void UpdateThresholds_меняет_пороги_на_лету()
    {
        var policy = new CryAttentionPolicy(0.55, 0.35, confirmations: 2);

        policy.UpdateThresholds(0.35, 0.20);

        Assert.False(policy.Observe(0.4f));
        Assert.True(policy.Observe(0.4f));
        Assert.True(policy.IsActive);
    }

    [Fact]
    public void Reset_снимает_подтверждение_и_активность()
    {
        var policy = new CryAttentionPolicy(0.55, 0.35, confirmations: 2);
        Assert.False(policy.Observe(0.9f));
        Assert.True(policy.Observe(0.9f));

        policy.Reset();

        Assert.False(policy.IsActive);
        Assert.False(policy.Observe(0.9f));
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void Нечисловая_вероятность_считается_нулём(float value)
    {
        var policy = new CryAttentionPolicy(0.55, 0.35, confirmations: 2);
        Assert.False(policy.Observe(0.9f));
        Assert.True(policy.Observe(0.9f));

        Assert.False(policy.Observe(value));
        Assert.False(policy.IsActive);
    }

    [Fact]
    public void Конструктор_валидирует_пороги_и_подтверждения()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CryAttentionPolicy(0.3, 0.5));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CryAttentionPolicy(1.1, 0.5));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CryAttentionPolicy(0.5, double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CryAttentionPolicy(0.5, 0.3, confirmations: 0));
    }
}
