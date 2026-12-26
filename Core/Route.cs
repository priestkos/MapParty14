namespace MapParty14.Core;

/// <summary>An aetheryte you can teleport to, with its position in its zone (from the Aetheryte and Level sheets).</summary>
public sealed record AetheryteSpot(uint Id, uint TerritoryId, float X, float Z, string Name);

/// <summary>What the route keeps smallest: time first (gil breaks ties), or gil first (time breaks ties).</summary>
public enum RouteGoal
{
    Fastest,
    Cheapest,
}

/// <summary>
/// How fast you get about. <see cref="YalmsPerSecond"/> is measured while you ride or fly when it can be, else
/// <see cref="RunYalmsPerSecond"/>; <see cref="LoadSeconds"/> is your measured loading screen, 0 until one is measured.
/// </summary>
public sealed record TravelPace(double YalmsPerSecond, bool SpeedMeasured, double LoadSeconds, bool LoadMeasured)
{
    /// <summary>Teleport casts in 5 s (Action sheet row 5, as Aetherpath's TravelTime.CastSeconds).</summary>
    public const int CastSeconds = 5;

    /// <summary>Running speed, 6 y/s: MappingTheRealm's on-foot figure, as Aetherpath's TravelTime uses it.</summary>
    public const double RunYalmsPerSecond = 6.0;

    public static readonly TravelPace Default = new(RunYalmsPerSecond, false, 0, false);
}

/// <summary>
/// What a teleport costs: the live list prices every attuned aetheryte from where you stand, exactly; the fee formula
/// (<see cref="TeleportFee"/>) prices it from any other zone, exact only when it reproduced every live price.
/// </summary>
public sealed class TeleportPrices
{
    public static readonly TeleportPrices None = new();

    /// <summary>The territory the live prices are from.</summary>
    public uint Here { get; init; }

    /// <summary>The game's teleport list by aetheryte id (attuned aetherytes only, housing left out). Empty = not read.</summary>
    public IReadOnlyDictionary<uint, LiveFare> Live { get; init; } = new Dictionary<uint, LiveFare>();

    public FeeMap? Map { get; init; }

    public FeeCheckResult Check { get; init; }

    /// <summary>True when the teleport list was read, so unattuned aetherytes can be left out.</summary>
    public bool AttunedKnown => Live.Count > 0;

    public bool CanTeleportTo(uint aetheryteId) => !AttunedKnown || Live.ContainsKey(aetheryteId);

    /// <summary>The fare from <paramref name="fromTerritory"/>, and whether it is exact; null when it cannot be worked out.</summary>
    public (long Gil, bool Exact)? Fare(uint fromTerritory, AetheryteSpot to)
    {
        Live.TryGetValue(to.Id, out var live);
        if (fromTerritory == Here && Live.ContainsKey(to.Id))
            return (live.Cost, true);
        if (Map is null || Map.IsEmpty || fromTerritory == 0)
            return null;
        return (TeleportFee.Price(Map.Base(fromTerritory, to.TerritoryId), live.Free, live.Favored, Check.Multiplier), Check.Exact);
    }
}

/// <summary>
/// One stop: the link, and how to get there from the stop before. <see cref="Teleport"/> null with
/// <see cref="Reachable"/> = fly or run on from where you are; not reachable = you are not in that zone and none of
/// its aetherytes is attuned. <see cref="Yalms"/> is the straight line from where the teleport lands (or from you).
/// </summary>
public sealed record RouteStop(MapLinkEntry Link, AetheryteSpot? Teleport, long? Fare, bool FareExact, double Yalms, int Seconds, bool Reachable, string? Source = null, Preview? Simulation = null);

public sealed class RouteHints
{
    public Dictionary<MapLinkEntry, Preview> Previews { get; } = [];
    public Dictionary<(MapLinkEntry? From, MapLinkEntry To), float> Paths { get; } = [];
}

/// <summary>The route and its totals. <see cref="Optimal"/>: every order was compared (12 links or fewer).</summary>
public sealed record RoutePlan(IReadOnlyList<RouteStop> Stops, int Seconds, long Gil, bool GilKnown, bool GilExact, bool Optimal)
{
    public static readonly RoutePlan Empty = new([], 0, 0, true, true, true);

    public int Teleports => Stops.Sum(s => s.Simulation?.Teleports ?? (s.Teleport is null ? 0 : 1));
}

/// <summary>
/// Orders the party's posted links into a route (N4). Each leg is the better of flying on from where you are (same
/// zone) or teleporting to any attuned aetheryte in the link's zone (another zone, or a closer one in yours): its
/// fare from the zone you leave, the 5 s cast, your loading screen, and the straight-line distance from the
/// aetheryte at your speed. Up to <see cref="ExactLimit"/> links every order is compared (Held-Karp); beyond that each
/// step takes the cheapest next leg. A suggestion only: nothing here moves you (decision 7).
/// Optional player previews and current-map path lengths refine the otherwise straight-line estimates.
/// </summary>
public static class RoutePlanner
{
    public const int ExactLimit = 12;

    /// <summary>A fare that cannot be worked out is ranked as the game's flat 999, but shown as unknown.</summary>
    private const long UnknownFare = TeleportFee.MissingTerritoryFee;

    private const long Unreachable = 10_000_000;

    private readonly record struct Leg(long Primary, long Secondary, RouteStop Stop);

    public static RoutePlan Plan(
        IReadOnlyList<MapLinkEntry> links,
        IReadOnlyList<AetheryteSpot> aetherytes,
        uint currentTerritory,
        float? x,
        float? z,
        TeleportPrices prices,
        TravelPace pace,
        RouteGoal goal, RouteHints? hints = null)
    {
        // Only the first leg can enter a zone by simulation without an attuned destination.
        bool CanReach(MapLinkEntry l) => l.TerritoryId == currentTerritory || hints?.Previews.ContainsKey(l) == true
                                         || aetherytes.Any(a => a.TerritoryId == l.TerritoryId && prices.CanTeleportTo(a.Id));
        var reachable = links.Where(CanReach).ToList();
        var stuck = links.Where(l => !CanReach(l)).OrderBy(l => l.Time).ThenBy(l => l.Id)
            .Select(l => new RouteStop(l, null, null, false, double.NaN, 0, false)).ToList();
        var (stops, legs) = Legs(reachable, aetherytes, currentTerritory, x, z, prices, pace, goal, hints);
        var n = stops.Count;
        if (n == 0)
            return stuck.Count == 0 ? RoutePlan.Empty : new RoutePlan(stuck, 0, 0, true, true, true);
        return Assemble(legs, n <= ExactLimit ? Exact(legs, n) : Greedy(legs, n), n <= ExactLimit, stuck);
    }

    /// <summary>The links in posting order, and legs[o, j]: from origin o (0 = where you are, i + 1 = link i) to link j.</summary>
    private static (List<MapLinkEntry> Stops, Leg[,] Legs) Legs(
        IReadOnlyList<MapLinkEntry> links, IReadOnlyList<AetheryteSpot> aetherytes, uint currentTerritory, float? x, float? z,
        TeleportPrices prices, TravelPace pace, RouteGoal goal, RouteHints? hints = null)
    {
        var stops = links.OrderBy(l => l.Time).ThenBy(l => l.Id).ToList();
        var n = stops.Count;
        var byZone = aetherytes.GroupBy(a => a.TerritoryId).ToDictionary(g => g.Key, g => g.ToList());
        var legs = new Leg[n + 1, n];
        for (var o = 0; o <= n; o++)
        {
            var (t, px, pz) = o == 0 ? (currentTerritory, x, z) : (stops[o - 1].TerritoryId, (float?)stops[o - 1].X, (float?)stops[o - 1].Z);
            for (var j = 0; j < n; j++)
                legs[o, j] = BestLeg(t, px, pz, stops[j], byZone, prices, pace, goal, hints, o == 0 ? null : stops[o - 1]);
        }

        return (stops, legs);
    }

    /// <summary>
    /// Tests only: the goal's (primary, secondary) total of one given order of the links (indices into posting order),
    /// so the planner can be checked against every permutation.
    /// </summary>
    internal static (long Primary, long Secondary) CostOf(
        IReadOnlyList<MapLinkEntry> links, IReadOnlyList<AetheryteSpot> aetherytes, uint currentTerritory, float? x, float? z,
        TeleportPrices prices, TravelPace pace, RouteGoal goal, IReadOnlyList<int> order)
    {
        var (_, legs) = Legs(links, aetherytes, currentTerritory, x, z, prices, pace, goal);
        long p = 0, s = 0;
        var prev = 0;
        foreach (var j in order)
        {
            p += legs[prev, j].Primary;
            s += legs[prev, j].Secondary;
            prev = j + 1;
        }

        return (p, s);
    }

    private static RoutePlan Assemble(Leg[,] legs, List<int> order, bool optimal, List<RouteStop> stuck)
    {
        var route = new List<RouteStop>(order.Count + stuck.Count);
        var prev = 0;
        foreach (var j in order)
        {
            route.Add(legs[prev, j].Stop);
            prev = j + 1;
        }

        route.AddRange(stuck);

        var reachable = route.Where(s => s.Reachable).ToList();
        return new RoutePlan(
            route,
            reachable.Sum(s => s.Seconds),
            reachable.Sum(s => s.Fare ?? 0),
            reachable.All(s => s.Teleport is null || s.Fare is not null),
            reachable.All(s => s.FareExact),
            optimal);
    }

    private static Leg BestLeg(
        uint fromTerritory, float? x, float? z, MapLinkEntry to,
        Dictionary<uint, List<AetheryteSpot>> byZone, TeleportPrices prices, TravelPace pace, RouteGoal goal,
        RouteHints? hints, MapLinkEntry? from)
    {
        Leg? best = null;
        void Consider(Leg leg)
        {
            if (best is not { } b || leg.Primary < b.Primary || (leg.Primary == b.Primary && leg.Secondary < b.Secondary))
                best = leg;
        }

        if (fromTerritory == to.TerritoryId && x is { } px && z is { } pz)
        {
            var straight = Dist(px, pz, to.X, to.Z);
            var distance = hints?.Paths.GetValueOrDefault((from, to)) ?? 0;
            var mesh = distance is > 0 and < 100000 && distance + 1 >= straight;
            var yalms = mesh ? distance : straight;
            var seconds = MoveSeconds(yalms, pace);
            Consider(Make(goal, seconds, 0, new RouteStop(to, null, null, true, yalms, seconds, true, mesh ? "Mesh" : null)));
        }

        if (byZone.TryGetValue(to.TerritoryId, out var here))
        {
            foreach (var a in here)
            {
                if (!prices.CanTeleportTo(a.Id))
                    continue;
                var fare = prices.Fare(fromTerritory, a);
                var yalms = Dist(a.X, a.Z, to.X, to.Z);
                var seconds = TravelPace.CastSeconds + (int)Math.Round(pace.LoadSeconds) + MoveSeconds(yalms, pace);
                Consider(Make(goal, seconds, fare?.Gil ?? UnknownFare,
                    new RouteStop(to, a, fare?.Gil, fare?.Exact ?? false, yalms, seconds, true)));
            }
        }

        if (from is null && hints?.Previews.GetValueOrDefault(to) is { } preview)
        {
            var button = here?.FirstOrDefault(a => a.Id == preview.FirstTeleport && prices.Live.ContainsKey(a.Id));
            var simulated = Make(goal, preview.Seconds, preview.Gil,
                new RouteStop(to, button, preview.Gil, false, double.NaN, preview.Seconds, true, "Simulation", preview));
            // Prefer the preview over straight-line timing, but compare measured paths and cheaper alternatives.
            if (best is not { } alternative || (alternative.Stop.Source != "Mesh" &&
                (goal == RouteGoal.Fastest || simulated.Primary <= alternative.Primary)))
                return simulated;
            Consider(simulated);
        }

        return best ?? new Leg(Unreachable, Unreachable, new RouteStop(to, null, null, false, double.NaN, 0, false));
    }

    private static Leg Make(RouteGoal goal, int seconds, long gil, RouteStop stop) =>
        goal == RouteGoal.Cheapest ? new Leg(gil, seconds, stop) : new Leg(seconds, gil, stop);

    private static int MoveSeconds(double yalms, TravelPace pace) =>
        (int)Math.Round(yalms / Math.Max(1, pace.YalmsPerSecond));

    /// <summary>Held-Karp over every subset: the cheapest open path from where you are through every link.</summary>
    private static List<int> Exact(Leg[,] legs, int n)
    {
        var full = (1 << n) - 1;
        var p = new long[1 << n, n];
        var s = new long[1 << n, n];
        var parent = new int[1 << n, n];
        for (var m = 0; m <= full; m++)
            for (var j = 0; j < n; j++)
            {
                p[m, j] = long.MaxValue;
                parent[m, j] = -1;
            }

        for (var j = 0; j < n; j++)
        {
            p[1 << j, j] = legs[0, j].Primary;
            s[1 << j, j] = legs[0, j].Secondary;
        }

        for (var m = 1; m <= full; m++)
            for (var last = 0; last < n; last++)
            {
                if ((m & (1 << last)) == 0 || p[m, last] == long.MaxValue)
                    continue;
                for (var next = 0; next < n; next++)
                {
                    if ((m & (1 << next)) != 0)
                        continue;
                    var nm = m | (1 << next);
                    var np = p[m, last] + legs[last + 1, next].Primary;
                    var ns = s[m, last] + legs[last + 1, next].Secondary;
                    if (np < p[nm, next] || (np == p[nm, next] && ns < s[nm, next]))
                    {
                        p[nm, next] = np;
                        s[nm, next] = ns;
                        parent[nm, next] = last;
                    }
                }
            }

        var end = 0;
        for (var j = 1; j < n; j++)
            if (p[full, j] < p[full, end] || (p[full, j] == p[full, end] && s[full, j] < s[full, end]))
                end = j;

        var order = new List<int>(n);
        for (int mask = full, cur = end; cur >= 0;)
        {
            order.Add(cur);
            var before = parent[mask, cur];
            mask &= ~(1 << cur);
            cur = before;
        }

        order.Reverse();
        return order;
    }

    /// <summary>More than <see cref="ExactLimit"/> links: take the cheapest next leg each time.</summary>
    private static List<int> Greedy(Leg[,] legs, int n)
    {
        var left = Enumerable.Range(0, n).ToList();
        var order = new List<int>(n);
        var from = 0;
        while (left.Count > 0)
        {
            var next = left.OrderBy(j => legs[from, j].Primary).ThenBy(j => legs[from, j].Secondary).First();
            left.Remove(next);
            order.Add(next);
            from = next + 1;
        }

        return order;
    }

    private static double Dist(float ax, float az, float bx, float bz) =>
        Math.Sqrt(((double)ax - bx) * ((double)ax - bx) + ((double)az - bz) * ((double)az - bz));
}
