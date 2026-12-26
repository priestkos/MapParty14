namespace MapParty14.Core;

/// <summary>
/// The map links party members posted, one current link per player (Map Party Assist's per-member link, F5), with
/// the one it replaced kept for "restore". With <see cref="DontOverwrite"/> a player's first link stays until it is
/// cleared. Not thread-safe: used from the framework thread; readers take <see cref="Snapshot"/>.
/// </summary>
public sealed class MapLinkBook
{
    private readonly Dictionary<string, MapLinkEntry> current = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MapLinkEntry> previous = new(StringComparer.Ordinal);
    private IReadOnlyList<MapLinkEntry> snapshot = [];

    public bool DontOverwrite { get; set; }

    /// <summary>Current links, oldest first. A new list after every change, safe to hold.</summary>
    public IReadOnlyList<MapLinkEntry> Snapshot => snapshot;

    /// <summary>Takes a posted link. Returns false when it was ignored (same as the current one, or overwrite off).</summary>
    public bool Post(MapLinkEntry link)
    {
        if (current.TryGetValue(link.Player, out var old))
        {
            if (old.TerritoryId == link.TerritoryId && MathF.Abs(old.X - link.X) < 0.5f && MathF.Abs(old.Z - link.Z) < 0.5f) return false;
            if (DontOverwrite) return false;
            previous[link.Player] = old;
        }
        current[link.Player] = link with { Cleared = false };
        Changed();
        return true;
    }

    /// <summary>Clears one player's link (their map was dug up, or by hand). The cleared link becomes the restorable one.</summary>
    public MapLinkEntry? Clear(string player)
    {
        if (!current.Remove(player, out var old)) return null;
        previous[player] = old;
        Changed();
        return old;
    }

    public void ClearAll()
    {
        foreach (var (k, v) in current) previous[k] = v;
        current.Clear();
        Changed();
    }

    /// <summary>Puts back the link a player had before the last clear or overwrite.</summary>
    public bool Restore(string player)
    {
        if (!previous.Remove(player, out var old)) return false;
        if (current.TryGetValue(player, out var now)) previous[player] = now;
        current[player] = old with { Cleared = false };
        Changed();
        return true;
    }

    public bool CanRestore(string player) => previous.ContainsKey(player);

    /// <summary>Gives the current link of a player its database id once it is saved.</summary>
    public void AssignId(string player, long id)
    {
        if (current.TryGetValue(player, out var l)) { current[player] = l with { Id = id }; Changed(); }
    }

    public MapLinkEntry? Of(string player) => current.GetValueOrDefault(player);

    /// <summary>The link nearest to (x, z) in the territory within <paramref name="radius"/>, and the runner-up's distance.</summary>
    public (MapLinkEntry Link, float Distance, float NextDistance)? Nearest(uint territory, float x, float z, float radius)
    {
        var near = current.Values
            .Where(l => l.TerritoryId == territory)
            .Select(l => (l, d: MathF.Sqrt((l.X - x) * (l.X - x) + (l.Z - z) * (l.Z - z))))
            .Where(t => t.d <= radius)
            .OrderBy(t => t.d).ThenBy(t => t.l.Time)
            .ToList();
        if (near.Count == 0) return null;
        return (near[0].l, near[0].d, near.Count > 1 ? near[1].d : float.PositiveInfinity);
    }

    /// <summary>Links grouped by zone (Map Party Assist's "Map Links by Zone" table, F8), largest group first.</summary>
    public IReadOnlyList<(uint TerritoryId, IReadOnlyList<MapLinkEntry> Links)> ByZone() =>
        current.Values.GroupBy(l => l.TerritoryId)
            .Select(g => (g.Key, (IReadOnlyList<MapLinkEntry>)g.OrderBy(l => l.Time).ToList()))
            .OrderByDescending(g => g.Item2.Count).ThenBy(g => g.Key)
            .ToList();

    /// <summary>The link closest to a position in its zone (F6 "highlight the closest link").</summary>
    public MapLinkEntry? Closest(uint territory, float x, float z) =>
        current.Values.Where(l => l.TerritoryId == territory)
            .OrderBy(l => (l.X - x) * (l.X - x) + (l.Z - z) * (l.Z - z))
            .FirstOrDefault();

    /// <summary>Loads links saved by an earlier load (only those not cleared).</summary>
    public void Load(IEnumerable<MapLinkEntry> links)
    {
        current.Clear();
        previous.Clear();
        foreach (var l in links.OrderBy(l => l.Time))
        {
            if (l.Cleared) previous[l.Player] = l;
            else current[l.Player] = l;
        }
        Changed();
    }

    private void Changed() => snapshot = current.Values.OrderBy(l => l.Time).ToList();
}

/// <summary>Your own deciphered map as the game reports it: grade and where its dig spot is.</summary>
public sealed record MyMapInfo(uint Rank, uint TerritoryId, float X, float Z);

/// <summary>Who a dug-up map most likely belonged to, and how sure that is.</summary>
public sealed record OwnerGuess(string? Owner, bool Inferred, uint? Rank, bool RankInferred, string? RankCandidates, string Reason, MapLinkEntry? Link);

/// <summary>
/// Decides the owner and grade of a map at the moment its coffer is found. The game names nobody: the coffer and
/// portal lines are always sent with you as their source (seen 2026-12-21), and no "uses Dig" line arrived that
/// night. What is known instead: where you stand when the coffer appears (next to the dig spot), the links party
/// members posted (they sit within 8 units of their spot, measured on that night's 5 links), and your own map from
/// the game (grade and spot). Rules, first match wins:
/// 1. your own map's spot is within <c>radius</c> and no other player's link is nearer: you, grade exact;
/// 2. the nearest posted link within <c>radius</c>: that player (inferred), grade from the spot at the link;
/// 3. nobody: owner unknown, grade from the spot where you stand.
/// A grade from a spot is inferred and lists every grade that shares the spot (Ophiotauroskin and Conceivably
/// Special share all 8 of theirs in the installed client).
/// </summary>
public static class OwnerInference
{
    public const float Radius = 25f;

    public static OwnerGuess Guess(uint territory, float? x, float? z, MapLinkBook links, string? me, MyMapInfo? mine, SpotIndex? spots, float radius = Radius)
    {
        if (x is not { } px || z is not { } pz)
            return new OwnerGuess(null, false, null, false, null, "no position", null);

        var near = links.Nearest(territory, px, pz, radius);
        if (me is not null && mine is { } m && m.TerritoryId == territory)
        {
            var dMine = Dist(m.X, m.Z, px, pz);
            var other = near is { } n && !Players.Same(n.Link.Player, me) ? n.Distance : float.PositiveInfinity;
            if (dMine <= radius && dMine <= other)
                return new OwnerGuess(me, false, m.Rank, false, null, $"your map's spot, {dMine:0} y away", near?.Link);
        }

        if (near is { } hit)
        {
            var (rank, cands) = Grade(spots, territory, hit.Link.X, hit.Link.Z);
            var owner = hit.Link.Player;
            var exact = me is not null && Players.Same(owner, me) && mine is { } mm && mm.TerritoryId == territory && Dist(mm.X, mm.Z, hit.Link.X, hit.Link.Z) <= 10;
            if (exact) return new OwnerGuess(me, false, mine!.Rank, false, null, "your map's spot", hit.Link);
            return new OwnerGuess(owner, true, rank, rank is not null, cands, $"nearest link, {hit.Distance:0} y away", hit.Link);
        }

        var (r2, c2) = Grade(spots, territory, px, pz);
        return new OwnerGuess(null, false, r2, r2 is not null, c2, "no link near the coffer", null);
    }

    /// <summary>The grades of the nearest dig spot within 10 units: first candidate, and all of them when more than one.</summary>
    public static (uint? Rank, string? Candidates) Grade(SpotIndex? spots, uint territory, float x, float z)
    {
        if (spots is null) return (null, null);
        var c = spots.Candidates(territory, x, z, 10f);
        if (c.Count == 0) return (null, null);
        // Every grade whose own spot is as close as the nearest one (within 1 unit) is equally likely.
        var best = c[0].Distance;
        var tied = c.Where(k => k.Distance <= best + 1f).Select(k => k.Rank).OrderBy(r => r).ToList();
        return (tied[0], tied.Count > 1 ? string.Join(',', tied) : null);
    }

    private static float Dist(float ax, float az, float bx, float bz) => MathF.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));
}
