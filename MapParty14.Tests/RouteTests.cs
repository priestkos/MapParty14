using MapParty14.Core;
using Xunit;

namespace MapParty14.Tests;

/// <summary>
/// The fee formula, ported with Aetherpath's own checks (KosHome tests/Aetherpath/logiccheck, sheet rows read from
/// client 2026.11.25 with Lumina; fees from forum.square-enix.com/ffxiv/threads/443522, Endwalker).
/// </summary>
public class TeleportFeeTests
{
    private static readonly Dictionary<uint, TelepoPoint> Points = new()
    {
        [137] = new(10392, 8516, 200, 0), [129] = new(9924, 8856, 200, 0), [134] = new(9974, 8632, 200, 0),
        [135] = new(10214, 8914, 200, 0), [138] = new(9824, 8384, 200, 0), [139] = new(10160, 8278, 200, 0),
        [180] = new(10294, 8126, 200, 0), [250] = new(9476, 8798, 200, 0), [132] = new(12212, 7646, 200, 0),
        [148] = new(12252, 7936, 200, 0), [152] = new(12628, 7794, 200, 0), [153] = new(12056, 8234, 200, 0),
        [154] = new(11814, 7702, 200, 0), [130] = new(11540, 9608, 200, 0), [628] = new(17734, 7326, 400, 0),
        [613] = new(17234, 6878, 400, 0), [614] = new(16430, 6918, 400, 0), [622] = new(16108, 6172, 400, 0),
        [759] = new(16316, 7248, 400, 0), [819] = new(1411, 783, 500, 1), [820] = new(670, 999, 500, 1),
        [813] = new(1248, 879, 500, 1), [814] = new(806, 896, 500, 1), [815] = new(1341, 1211, 500, 1),
        [156] = new(11376, 8388, 200, 0),
    };

    private static readonly Dictionary<byte, TelepoRelayRow> Relays = new()
    {
        [0] = new() { Wrap = 9250, Hops = [new(0, 0, 0), new(156, 819, 100), new(958, 959, 300), new(156, 961, 200), new(956, 960, 300), new(957, 1077, 100), new(958, 1162, 400), new(1189, 1192, 100), new(1189, 1265, 100)] },
        [1] = new() { Wrap = 100000, Hops = [new(819, 156, 100), new(0, 0, 0), new(819, 959, 1740), new(819, 961, 100), new(819, 960, 1622), new(819, 1077, 1029), new(819, 1162, 1840), new(819, 1192, 1310), new(819, 1265, 1310)] },
    };

    internal static readonly FeeMap Map = new(Points, Relays);

    [Fact]
    public void MatchesTheForumFeesFromCostaDelSol()
    {
        var forum = new (uint T, long Fee)[]
        {
            (129, 215), (134, 186), (135, 187), (137, 100), (138, 216), (139, 166), (180, 180), (250, 291), (132, 503),
            (148, 489), (152, 569), (153, 437), (154, 427), (130, 416), (628, 1442), (613, 1394), (614, 1299), (622, 1291),
            (759, 1276), (819, 498), (820, 744), (813, 558), (814, 694), (815, 636),
        };
        Assert.All(forum, f => Assert.Equal(f.Fee, Map.Base(137, f.T)));
    }

    [Fact]
    public void HalvesAboveAThousandAndChargesFlat999ForAMissingZone()
    {
        Assert.Equal(1504, Map.Base(129, 628)); // Limsa -> Kugane: 2,009 before halving
        Assert.Null(Map.Base(137, 99999));
        Assert.Equal(999, TeleportFee.Charge(null, 2, 100));
        Assert.Equal(499, TeleportFee.Charge(null, 1, 50));
    }

    [Fact]
    public void ChargeFloorsAtEachStepAndLegWrapsRound()
    {
        Assert.Equal(721, TeleportFee.Charge(1442, 2, 100));
        Assert.Equal(721, TeleportFee.Charge(1443, 2, 100));
        Assert.Equal(150, TeleportFee.Charge(215, 1, 70));
        Assert.Equal(74, TeleportFee.Charge(215, 2, 70));
        var a = new TelepoPoint(1000, 5000, 200, 0);
        var b = new TelepoPoint(19000, 5000, 200, 0);
        Assert.Equal((500 + 500) / 5, TeleportFee.Leg(a, b, 9250));
        Assert.Equal((18000 + 500) / 5, TeleportFee.Leg(a, b, 100000));
    }

    private static List<LiveFare> LiveFrom(uint here, int multiplier, params (uint Ae, uint T, bool Fav)[] rows) =>
        rows.Select(r => new LiveFare(r.Ae, r.T, (uint)TeleportFee.Charge(Map.Base(here, r.T), r.Fav ? 2 : 1, multiplier), r.Fav, false)).ToList();

    [Fact]
    public void CheckPinsTheBonusAndRefusesAPriceOneGilOff()
    {
        var plain = LiveFrom(137, 100, (8, 129, false), (9, 628, true), (10, 819, false));
        Assert.Equal(new FeeCheckResult(true, 100, 3, 0), FeeCheck.Check(137, plain, Map, 100));

        var reduced = LiveFrom(137, 70, (8, 129, false), (9, 628, true), (10, 819, false));
        var r = FeeCheck.Check(137, reduced, Map, 70);
        Assert.True(r.Exact);
        Assert.Equal(70, r.Multiplier);

        var off = plain.Select((f, i) => i == 0 ? f with { Cost = f.Cost + 1 } : f).ToList();
        var o = FeeCheck.Check(137, off, Map, 100);
        Assert.False(o.Exact);
        Assert.Equal(1, o.Mismatches);

        var favouredOnly = LiveFrom(137, 100, (9, 628, true));
        Assert.False(FeeCheck.Check(137, favouredOnly, Map, null).Exact); // nothing at full price pins the bonus down
        Assert.False(FeeCheck.Check(137, plain, new FeeMap(new Dictionary<uint, TelepoPoint>(), new Dictionary<byte, TelepoRelayRow>()), 100).Exact);
    }

    [Fact]
    public void FareIsLiveFromHereAndTheFormulaFromAnywhereElse()
    {
        var live = LiveFrom(137, 100, (8, 129, false), (9, 628, true), (10, 819, false))
            .Select(f => f.AetheryteId == 10 ? f with { Cost = 0, Free = true } : f).ToDictionary(f => f.AetheryteId);
        var prices = new TeleportPrices { Here = 137, Live = live, Map = Map, Check = FeeCheck.Check(137, live.Values.ToList(), Map, 100) };
        Assert.Equal<(long, bool)?>((215L, true), prices.Fare(137, new AetheryteSpot(8, 129, 0, 0, "Limsa")));
        Assert.Equal<(long, bool)?>((752L, true), prices.Fare(129, new AetheryteSpot(9, 628, 0, 0, "Kugane"))); // favored from Limsa: 1,504 / 2
        Assert.Equal<(long, bool)?>((0L, true), prices.Fare(129, new AetheryteSpot(10, 819, 0, 0, "Crystarium"))); // the free destination
        Assert.False(prices.CanTeleportTo(11));
        Assert.Null(TeleportPrices.None.Fare(129, new AetheryteSpot(8, 129, 0, 0, "Limsa")));
    }
}

public class RoutePlannerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 21, 8, 27, 0, TimeSpan.Zero);

    private static MapLinkEntry L(string p, uint terr, float x, float z, int sec = 0) => new(sec, p, terr, 700, x, z, T0.AddSeconds(sec));

    private static readonly TravelPace Pace = new(10, true, 10, true);

    // Three zones in one fee region on a line: A (1) - B (2) - C (3), 5,000 units apart.
    private static readonly FeeMap Line = new(
        new Dictionary<uint, TelepoPoint> { [1] = new(0, 0, 100, 0), [2] = new(5000, 0, 100, 0), [3] = new(10000, 0, 100, 0) },
        new Dictionary<byte, TelepoRelayRow> { [0] = new() { Wrap = 100000, Hops = [new(0, 0, 0)] } });

    private static TeleportPrices PricesFrom(uint here, FeeMap map, IEnumerable<AetheryteSpot> attuned, int multiplier = 100)
    {
        var live = attuned.ToDictionary(a => a.Id, a => new LiveFare(a.Id, a.TerritoryId, (uint)TeleportFee.Charge(map.Base(here, a.TerritoryId), 1, multiplier), false, false));
        return new TeleportPrices { Here = here, Live = live, Map = map, Check = FeeCheck.Check(here, live.Values.ToList(), map, multiplier) };
    }

    [Fact]
    public void TeleportsAcrossItsOwnZoneWhenThatIsFasterAndFliesWhenGilCounts()
    {
        var aes = new[] { new AetheryteSpot(1, 1, 0, 0, "Near you"), new AetheryteSpot(2, 1, 990, 0, "Far side") };
        var prices = PricesFrom(1, Line, aes);
        var link = new[] { L("A", 1, 1000, 0) };

        var fast = RoutePlanner.Plan(link, aes, 1, 0, 0, prices, Pace, RouteGoal.Fastest);
        Assert.Equal("Far side", fast.Stops[0].Teleport!.Name); // 5 s cast + 10 s load + 1 s beats 100 s of flying
        Assert.Equal(16, fast.Seconds);
        Assert.Equal(100, fast.Gil); // same territory: one leg of 0 units, (0 + 500) / 5

        var cheap = RoutePlanner.Plan(link, aes, 1, 0, 0, prices, Pace, RouteGoal.Cheapest);
        Assert.Null(cheap.Stops[0].Teleport);
        Assert.Equal(100, cheap.Seconds);
        Assert.Equal(0, cheap.Gil);
    }

    [Fact]
    public void PricesLaterLegsFromTheZoneYouLeaveNotFromHere()
    {
        var aes = new[] { new AetheryteSpot(1, 1, 0, 0, "A"), new AetheryteSpot(2, 2, 0, 0, "B"), new AetheryteSpot(3, 3, 0, 0, "C") };
        var prices = PricesFrom(1, Line, aes);
        var route = RoutePlanner.Plan([L("c", 3, 0, 0, 0), L("b", 2, 0, 0, 1)], aes, 1, 0, 0, prices, Pace, RouteGoal.Cheapest);
        Assert.Equal(["b", "c"], route.Stops.Select(s => s.Link.Player));
        Assert.Equal(Line.Base(1, 2), route.Stops[0].Fare); // 1,050 from A
        Assert.Equal(Line.Base(2, 3), route.Stops[1].Fare); // 1,050 from B, not A -> C's 1,550
        Assert.True(route.GilExact);
        Assert.Equal(2100, route.Gil);
    }

    [Fact]
    public void SkipsUnattunedAetherytesAndPutsUnreachableLinksLast()
    {
        var aes = new[] { new AetheryteSpot(1, 1, 0, 0, "A"), new AetheryteSpot(2, 2, 0, 0, "B (attuned)"), new AetheryteSpot(3, 2, 500, 0, "B2 (not)") };
        var prices = PricesFrom(1, Line, aes.Take(2));
        var route = RoutePlanner.Plan([L("x", 9, 0, 0, 0), L("b", 2, 500, 0, 1)], aes, 1, 0, 0, prices, Pace, RouteGoal.Fastest);
        Assert.Equal(["b", "x"], route.Stops.Select(s => s.Link.Player));
        Assert.Equal("B (attuned)", route.Stops[0].Teleport!.Name);
        Assert.False(route.Stops[1].Reachable);
        Assert.Equal(15 + 50, route.Seconds); // the unreachable stop adds nothing
    }

    [Fact]
    public void UnknownFaresAreShownAsUnknown()
    {
        var aes = new[] { new AetheryteSpot(2, 2, 0, 0, "B") };
        var route = RoutePlanner.Plan([L("b", 2, 0, 0)], aes, 1, 0, 0, TeleportPrices.None, Pace, RouteGoal.Cheapest);
        Assert.Null(route.Stops[0].Fare);
        Assert.False(route.GilKnown);
    }

    [Fact]
    public void FindsTheBestOfEveryOrderOnRandomNights()
    {
        var rng = new Random(20261221);
        for (var night = 0; night < 150; night++)
        {
            var zones = new uint[] { 1, 2, 3 };
            var map = new FeeMap(
                zones.ToDictionary(z => z, _ => new TelepoPoint((ushort)rng.Next(0, 9000), (ushort)rng.Next(0, 9000), 200, 0)),
                new Dictionary<byte, TelepoRelayRow> { [0] = new() { Wrap = 100000, Hops = [new(0, 0, 0)] } });
            var aes = new List<AetheryteSpot>();
            uint id = 1;
            foreach (var z in zones)
                for (var k = 0; k < 3; k++)
                    aes.Add(new AetheryteSpot(id++, z, rng.Next(-900, 900), rng.Next(-900, 900), $"ae{id}"));
            // Some aetherytes not attuned, but every zone keeps one, so every link is in the search.
            var attuned = aes.Where((a, i) => i % 3 == 0 || rng.NextDouble() < 0.7).ToList();
            var here = zones[rng.Next(3)];
            var prices = PricesFrom(here, map, attuned, rng.Next(2) == 0 ? 100 : 70);
            var pace = new TravelPace(rng.Next(6, 21), true, rng.Next(0, 16), true);
            var n = rng.Next(1, 7);
            var links = Enumerable.Range(0, n).Select(i => L($"p{i}", zones[rng.Next(3)], rng.Next(-900, 900), rng.Next(-900, 900), i)).ToList();
            float? x = rng.Next(-900, 900), z0 = rng.Next(-900, 900);

            foreach (var goal in new[] { RouteGoal.Fastest, RouteGoal.Cheapest })
            {
                var plan = RoutePlanner.Plan(links, aes, here, x, z0, prices, pace, goal);
                Assert.True(plan.Optimal);
                Assert.Equal(n, plan.Stops.Count);
                var order = plan.Stops.Select(s => links.IndexOf(s.Link)).ToList();
                Assert.Equal(n, order.Distinct().Count());
                var got = RoutePlanner.CostOf(links, aes, here, x, z0, prices, pace, goal, order);
                var best = Permutations(Enumerable.Range(0, n).ToList())
                    .Select(p => RoutePlanner.CostOf(links, aes, here, x, z0, prices, pace, goal, p))
                    .Min();
                Assert.Equal(best, got);
            }
        }
    }

    [Fact]
    public void MoreThanTwelveLinksFallsBackToCheapestNextStep()
    {
        var aes = new[] { new AetheryteSpot(1, 1, 0, 0, "A") };
        var links = Enumerable.Range(0, 13).Select(i => L($"p{i}", 1, i * 50, 0, i)).Reverse().ToList();
        var plan = RoutePlanner.Plan(links, aes, 1, 0, 0, PricesFrom(1, Line, aes), Pace, RouteGoal.Cheapest);
        Assert.False(plan.Optimal);
        Assert.Equal(Enumerable.Range(0, 13).Select(i => $"p{i}"), plan.Stops.Select(s => s.Link.Player));
        Assert.Empty(RoutePlanner.Plan([], aes, 1, 0, 0, TeleportPrices.None, Pace, RouteGoal.Fastest).Stops);
    }

    private static IEnumerable<List<int>> Permutations(List<int> items)
    {
        if (items.Count <= 1)
        {
            yield return items.ToList();
            yield break;
        }

        foreach (var first in items)
            foreach (var rest in Permutations(items.Where(i => i != first).ToList()))
                yield return [first, .. rest];
    }
}

public class TravelMeterTests
{
    [Fact]
    public void SpeedNeedsHalfAMinuteAndIgnoresStandingAndJumps()
    {
        var m = new SpeedMeter();
        for (var i = 0; i < SpeedMeter.MinSamples - 1; i++) m.Add(20, 1);
        Assert.Null(m.Estimate);
        m.Add(0.2, 1);   // standing
        m.Add(500, 1);   // a position jump
        m.Add(20, 10);   // a gap, not a one-second sample
        Assert.Null(m.Estimate);
        m.Add(20, 1);
        Assert.Equal(20, m.Estimate);
        for (var i = 0; i < 10; i++) m.Add(5, 1); // landing, turning
        Assert.Equal(20, m.Estimate);
    }

    [Fact]
    public void LoadIsTheMedianOfTheLastTen()
    {
        var m = new LoadMeter();
        Assert.Null(m.Estimate);
        foreach (var s in new[] { 6.0, 7, 30, 6.5, 0.1, 200 }) m.Add(s);
        Assert.Equal(4, m.Count);
        Assert.Equal(7, m.Estimate);
        for (var i = 0; i < 20; i++) m.Add(4);
        Assert.Equal(LoadMeter.Keep, m.Count);
        Assert.Equal(4, m.Estimate);
    }
}
