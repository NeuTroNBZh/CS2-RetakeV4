namespace RetakeV4.Domain.Common;

// One message per player and per delay, for reactions to something a player can repeat at will.
public sealed class PlayerCooldown(TimeSpan delay)
{
    private readonly Dictionary<PlayerId, DateTimeOffset> _next = new();

    public bool TryUse(PlayerId player, DateTimeOffset now)
    {
        if (_next.TryGetValue(player, out var next) && now < next)
        {
            return false;
        }
        _next[player] = now + delay;
        return true;
    }
}
