using RetakeV4.Domain.Common;

namespace RetakeV4.Domain.Tests.Common;

public class PlayerCooldownTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 20, 0, 0, TimeSpan.Zero);
    private readonly PlayerCooldown _cooldown = new(TimeSpan.FromSeconds(5));

    [Fact]
    public void RepeatedUse_IsRefused_UntilTheDelayIsOver()
    {
        Assert.True(_cooldown.TryUse(new PlayerId(1), Now));
        Assert.False(_cooldown.TryUse(new PlayerId(1), Now.AddSeconds(4)));
        Assert.True(_cooldown.TryUse(new PlayerId(1), Now.AddSeconds(5)));
    }

    [Fact]
    public void Players_AreIndependent()
    {
        Assert.True(_cooldown.TryUse(new PlayerId(1), Now));
        Assert.True(_cooldown.TryUse(new PlayerId(2), Now));
    }
}
