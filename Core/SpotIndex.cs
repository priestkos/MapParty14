namespace MapParty14.Core;

/// <summary>One dig spot from the TreasureSpot sheet: the map grade it belongs to and where its Level row sits.</summary>
public readonly record struct DigSpot(uint Rank, uint TerritoryId, float X, float Z, float? Height = null);

/// <summary>A grade a dig position could belong to, with the distance to its nearest spot of that grade.</summary>
public readonly record struct RankCandidate(uint Rank, float Distance);

/// <summary>
/// Infers a map's grade from where it was dug. Spots are shared between grades: in the installed client (read
/// 2026-12-16) 184 of 821 Level rows belong to more than one grade, and 368 of 1,005 spots lie within 5 units of
/// another grade's spot in the same zone. So the answer is a list of candidates, nearest first, and the caller
/// marks a single-candidate answer as inferred and a multi-candidate one as ambiguous.
/// </summary>
public sealed class SpotIndex
{
    private readonly Dictionary<uint, List<DigSpot>> byTerritory;

    public int Count { get; }

    public float? Height(MapLinkEntry link)
    {
        if (!byTerritory.TryGetValue(link.TerritoryId, out var spots)) return null;
        var heights = spots.Where(s => MathF.Pow(s.X - link.X, 2) + MathF.Pow(s.Z - link.Z, 2) <= 25)
            .Select(s => s.Height).Distinct().Take(2).ToArray();
        return heights.Length == 1 ? heights[0] : null;
    }

    public SpotIndex(IEnumerable<DigSpot> spots)
    {
        byTerritory = spots.GroupBy(s => s.TerritoryId).ToDictionary(g => g.Key, g => g.ToList());
        Count = byTerritory.Values.Sum(l => l.Count);
    }

    /// <summary>
    /// Every grade with a spot within <paramref name="radius"/> of (x, z) in the territory, nearest first; ties keep
    /// the lower rank id first so the order is stable.
    /// </summary>
    public IReadOnlyList<RankCandidate> Candidates(uint territoryId, float x, float z, float radius = 5f)
    {
        if (!byTerritory.TryGetValue(territoryId, out var spots) || !float.IsFinite(x) || !float.IsFinite(z))
            return [];
        var r2 = radius * radius;
        return spots
            .Select(s => (s.Rank, D2: (s.X - x) * (s.X - x) + (s.Z - z) * (s.Z - z)))
            .Where(t => t.D2 <= r2)
            .GroupBy(t => t.Rank)
            .Select(g => new RankCandidate(g.Key, MathF.Sqrt(g.Min(t => t.D2))))
            .OrderBy(c => c.Distance).ThenBy(c => c.Rank)
            .ToList();
    }

    /// <summary>How many spots lie within <paramref name="radius"/> of a spot of another grade in the same zone.</summary>
    public int SharedSpots(float radius = 5f) =>
        byTerritory.Values.Sum(list => list.Count(p => list.Any(q => q.Rank != p.Rank && MathF.Abs(q.X - p.X) < radius && MathF.Abs(q.Z - p.Z) < radius)));
}
