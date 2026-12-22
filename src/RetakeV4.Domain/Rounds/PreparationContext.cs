using RetakeV4.Domain.Common;
using RetakeV4.Domain.Geometry;
using RetakeV4.Domain.Loadouts;

namespace RetakeV4.Domain.Rounds;

public sealed record PreparationContext(int RoundNumber)
{
    public int RoundsPlayed { get; init; }

    public string? RoundType { get; init; }

    public BombSite? Site { get; init; }

    public PlayerId? Planter { get; init; }

    // Spawn of the planter, on the bomb site: the bomb still goes there when another player has to plant it.
    public Vec3? PlantPosition { get; init; }

    public RoundTypeDefinition? RoundTypeDefinition { get; init; }
}
