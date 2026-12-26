using System.Text.Json;
using MapParty14.Core;
using Microsoft.Data.Sqlite;
using Xunit;

namespace MapParty14.Tests;

public class LogSignalTests
{
    [Theory]
    [InlineData(3759u, new uint[] { }, SignalKind.CofferFound)]
    [InlineData(3759u, new uint[] { 1 }, SignalKind.PortalFound)]
    [InlineData(3770u, new uint[] { 55011 }, SignalKind.PortalAppeared)]
    [InlineData(3766u, new uint[] { 39591 }, SignalKind.MapCrumbled)]
    [InlineData(4405u, new uint[] { 39591 }, SignalKind.MapCrumbled)]
    [InlineData(3777u, new uint[] { }, SignalKind.StageCleared)]
    [InlineData(3800u, new uint[] { }, SignalKind.StageCleared)]
    [InlineData(11270u, new uint[] { }, SignalKind.StageCleared)]
    [InlineData(9366u, new uint[] { 0 }, SignalKind.StageCleared)]
    [InlineData(9366u, new uint[] { 1 }, SignalKind.StageRetreat)]
    [InlineData(9360u, new uint[] { 0 }, SignalKind.StageCleared)]
    [InlineData(9360u, new uint[] { 1 }, SignalKind.StageRetreat)]
    [InlineData(11262u, new uint[] { }, SignalKind.FeverStart)]
    [InlineData(11265u, new uint[] { }, SignalKind.FeverEnd)]
    [InlineData(11274u, new uint[] { 50, 1 }, SignalKind.FeverEnd)]
    [InlineData(9354u, new uint[] { 12033, 0 }, SignalKind.Ejected)]
    [InlineData(9355u, new uint[] { }, SignalKind.Ejected)]
    [InlineData(1534u, new uint[] { 55011 }, SignalKind.DutyEnded)]
    [InlineData(1258u, new uint[] { 3430 }, SignalKind.Gil)]
    [InlineData(2164u, new uint[] { 15, 28, 0, 0, 0 }, SignalKind.Currency)]
    [InlineData(1254u, new uint[] { 41653, 1, 0, 0 }, SignalKind.LootListed)]
    public void IdsMapToTheirMeaning(uint id, uint[] p, SignalKind kind)
    {
        Assert.Equal(kind, LogSignals.Parse(id, p)!.Kind);
        Assert.True(LogSignals.Known(id));
    }

    [Fact]
    public void UnknownIdsAndCombatLinesAreIgnored()
    {
        foreach (var id in new uint[] { 533, 526, 510, 9350, 9356, 1531, 3755, 3756, 3765 })
        {
            Assert.Null(LogSignals.Parse(id, [0, 0]));
            Assert.False(LogSignals.Known(id));
        }
    }

    [Theory]
    [InlineData(1u, SummonTier.Failed)]
    [InlineData(2u, SummonTier.Lesser)]
    [InlineData(3u, SummonTier.Greater)]
    [InlineData(4u, SummonTier.Elder)]
    [InlineData(5u, SummonTier.Abomination)]
    [InlineData(6u, SummonTier.Shift)]
    public void RouletteSummonTiersFollowTheSheetSwitch(uint lnum1, SummonTier tier)
    {
        var s = LogSignals.Parse(9353, [lnum1, 12019])!;
        Assert.Equal(tier, s.Tier);
        Assert.Equal(12019u, s.Arg);
    }

    [Fact]
    public void SavedSummonCarriesBothMonsters()
    {
        // 2026-12-21: "An unknown force drives off the kalypso ... The elder summon, Phaethon, appears!" = [4, 12026, 12033]
        var s = LogSignals.Parse(9352, [4, 12026, 12033])!;
        Assert.Equal(SummonTier.Elder, s.Tier);
        Assert.True(s.Saved);
        Assert.Equal(12026u, s.Arg);
        Assert.Equal(12033u, s.Arg2);
    }

    [Theory]
    [InlineData(6998u, 1u, 2)]
    [InlineData(6998u, 6u, 7)]
    [InlineData(9365u, 1u, 2)]
    [InlineData(9365u, 4u, 5)]
    public void GateNumberIsTheStageEntered(uint id, uint lnum1, int stage) => Assert.Equal(stage, LogSignals.Parse(id, [lnum1])!.Stage);

    [Fact]
    public void SlotsTiersAndHqSplit()
    {
        Assert.Equal(SummonTier.Final, LogSignals.Parse(11269, [4, 0])!.Tier);
        Assert.Null(LogSignals.Parse(11269, [9, 0]));
        Assert.Equal((36107u, true), LogSignals.SplitHq(1036107));
        Assert.Equal((41653u, false), LogSignals.SplitHq(41653));
        var c = LogSignals.Parse(2164, [15, 28])!;
        Assert.Equal((28u, 15u), (c.Arg, c.Arg2));
    }
}

public class StageStateTests
{
    private static readonly TreasureDuty Gymnasion = TreasureDuties.FromCfc(909)!;
    private static readonly TreasureDuty Aquapolis = TreasureDuties.FromCfc(179)!;
    private static readonly TreasureDuty Lyhe = TreasureDuties.FromCfc(688)!;
    private static readonly TreasureDuty Oneiron = TreasureDuties.FromCfc(1060)!;

    private static StageState Run(TreasureDuty d, params (uint Id, uint[] P)[] lines)
    {
        var s = StageState.Start;
        foreach (var (id, p) in lines) if (LogSignals.Parse(id, p) is { } sig) s = s.Apply(d, sig);
        return s;
    }

    [Fact]
    public void GymnasionRunOneEndsAtStageFour()
    {
        // The 2026-12-21 night, run 1: three trials passed, the fourth invocation failed, devoured, ended.
        var s = Run(Gymnasion, (9353, [3, 12019]), (9366, [0]), (9353, [3, 12016]), (9366, [0]), (9353, [4, 12022]), (9366, [0]),
            (9353, [1, 12033]), (1534, [55011]), (9354, [12033, 0]));
        Assert.Equal(new StageState(4, 3, false, true), s);
        Assert.False(Gymnasion.IsFinal(s.Stage));
    }

    [Fact]
    public void GymnasionRunTwoClearsTheFinalStage()
    {
        var s = Run(Gymnasion, (9353, [2, 11997]), (9366, [0]), (9353, [2, 12009]), (9366, [0]), (9353, [4, 12021]), (9366, [0]),
            (9353, [4, 12022]), (9366, [0]), (9353, [1, 12033]), (9352, [4, 12026, 12033]));
        Assert.Equal(5, s.Stage);
        Assert.True(Gymnasion.IsFinal(s.Stage));
        Assert.False(s.Cleared);
        s = s.Completed(Gymnasion);
        s = s.Apply(Gymnasion, LogSignals.Parse(9366, [0])!); // the last "trial is passed" arrives after DutyCompleted
        Assert.True(s.Cleared);
        Assert.Equal(5, s.Stage);
        Assert.False(s.Apply(Gymnasion, LogSignals.Parse(1534, [55011])!).Failed); // a cleared run is never failed
    }

    [Fact]
    public void AbominationRetreatPassesTheStage() =>
        Assert.Equal(2, Run(Gymnasion, (9353, [5, 1]), (9366, [1])).Stage);

    [Fact]
    public void DoorsFollowTheGateAndNeverPassTheLastStage()
    {
        var s = Run(Aquapolis, (3777, []), (6998, [1]), (3777, []), (6998, [2]));
        Assert.Equal(3, s.Stage);
        s = Run(Aquapolis, (6998, [6]), (3777, []));
        Assert.Equal(7, s.Stage);
        Assert.True(s.Cleared);
        Assert.Equal(5, Run(Lyhe, (9365, [4])).Stage);
        Assert.True(Run(Lyhe, (9365, [2]), (1534, [55006])).Failed);
    }

    [Fact]
    public void SlotsCountFeverDreamsAsAStage()
    {
        var s = Run(Oneiron, (11269, [1, 0]), (11270, []), (11262, []), (11274, [60, 1]), (11269, [3, 0]));
        Assert.Equal(3, s.Stage);
        Assert.Equal(2, s.Passes);
    }
}

public class MapLinkBookTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 21, 8, 27, 0, TimeSpan.Zero);
    private static MapLinkEntry L(string p, float x, float z, int sec = 0, uint terr = 961) => new(0, p, terr, 700, x, z, T0.AddSeconds(sec));

    [Fact]
    public void OneLinkPerPlayerWithRestore()
    {
        var b = new MapLinkBook();
        Assert.True(b.Post(L("A", 53.6f, 159.3f)));
        Assert.False(b.Post(L("A", 53.6f, 159.3f, 5))); // same spot again
        Assert.True(b.Post(L("A", -232.4f, 477.3f, 10)));
        Assert.Single(b.Snapshot);
        Assert.Equal(-232.4f, b.Of("A")!.X);
        Assert.True(b.Restore("A"));
        Assert.Equal(53.6f, b.Of("A")!.X);
        b.Clear("A");
        Assert.Null(b.Of("A"));
        Assert.True(b.CanRestore("A"));
    }

    [Fact]
    public void DontOverwriteKeepsTheFirstLink()
    {
        var b = new MapLinkBook { DontOverwrite = true };
        b.Post(L("A", 1, 1));
        Assert.False(b.Post(L("A", 100, 100, 5)));
        Assert.Equal(1f, b.Of("A")!.X);
    }

    [Fact]
    public void NearestAndZoneGroups()
    {
        var b = new MapLinkBook();
        b.Post(L("A", 53.6f, 159.3f));
        b.Post(L("B", 377.3f, -196.8f, 1));
        b.Post(L("C", -472.9f, 581.7f, 2));
        b.Post(L("D", 10, 10, 3, terr: 960));
        var n = b.Nearest(961, 375, -190, 25)!.Value;
        Assert.Equal("B", n.Link.Player);
        Assert.True(float.IsPositiveInfinity(n.NextDistance));
        Assert.Null(b.Nearest(961, 0, 0, 25));
        var zones = b.ByZone();
        Assert.Equal(961u, zones[0].TerritoryId);
        Assert.Equal(3, zones[0].Links.Count);
        Assert.Equal("A", b.Closest(961, 60, 160)!.Player);
    }
}

public class OwnerInferenceTests
{
    // Elpis (961) Ophiotauroskin (24) and Conceivably Special (26) spots from the installed client: they share all 8.
    private static readonly SpotIndex Elpis = new(new[]
    {
        (286.7f, 142.8f), (54.0f, 158.1f), (-230.3f, 478.5f), (378.4f, -196.2f), (422.3f, -598.2f), (-423.9f, -635.2f), (-480.3f, 584.6f), (784.1f, -145.1f),
    }.SelectMany(p => new[] { new DigSpot(24, 961, p.Item1, p.Item2), new DigSpot(26, 961, p.Item1, p.Item2) }));

    private static MapLinkBook Night()
    {
        // The five links of 2026-12-21 (world X/Z = RawX/RawY ÷ 1000), anonymised.
        var t = new DateTimeOffset(2026, 12, 21, 8, 27, 46, TimeSpan.Zero);
        var b = new MapLinkBook();
        b.Post(new(0, "A@W", 961, 700, 53.583f, 159.333f, t));
        b.Post(new(0, "B@W", 961, 700, 377.25f, -196.75f, t.AddSeconds(7)));
        b.Post(new(0, "C@W", 961, 700, -472.886f, 581.734f, t.AddSeconds(10)));
        b.Post(new(0, "Me@W", 961, 700, 286.727f, 142.834f, t.AddSeconds(18)));
        return b;
    }

    [Fact]
    public void NearestLinkOwnsTheMapAndTheGradeStaysAmbiguous()
    {
        var g = OwnerInference.Guess(961, 380f, -190f, Night(), "Me@W", null, Elpis);
        Assert.Equal("B@W", g.Owner);
        Assert.True(g.Inferred);
        Assert.Equal(24u, g.Rank);
        Assert.True(g.RankInferred);
        Assert.Equal("24,26", g.RankCandidates);
    }

    [Fact]
    public void YourOwnMapWinsWhenItsSpotIsWhereYouDug()
    {
        var mine = new MyMapInfo(24, 961, 286.7f, 142.8f);
        var g = OwnerInference.Guess(961, 288f, 140f, Night(), "Me@W", mine, Elpis);
        Assert.Equal("Me@W", g.Owner);
        Assert.False(g.Inferred);
        Assert.Equal(24u, g.Rank);
        Assert.False(g.RankInferred);
        Assert.Null(g.RankCandidates);
    }

    [Fact]
    public void YourMapElsewhereDoesNotTakeSomeoneElsesCoffer()
    {
        var mine = new MyMapInfo(24, 961, 286.7f, 142.8f);
        var g = OwnerInference.Guess(961, 55f, 160f, Night(), "Me@W", mine, Elpis);
        Assert.Equal("A@W", g.Owner);
        Assert.True(g.Inferred);
    }

    [Fact]
    public void ACloserLinkBeatsYourOwnSpotNearby()
    {
        var b = Night();
        b.Post(new(0, "D@W", 961, 700, 300f, 150f, DateTimeOffset.UnixEpoch));
        var mine = new MyMapInfo(24, 961, 286.7f, 142.8f);
        var g = OwnerInference.Guess(961, 299f, 149f, b, "Me@W", mine, Elpis); // 14 y from your spot, 1.4 y from D's link
        Assert.Equal("D@W", g.Owner);
    }

    [Fact]
    public void NoLinkNearMeansUnknownOwnerWithTheSpotsGrade()
    {
        var g = OwnerInference.Guess(961, 422f, -598f, Night(), "Me@W", null, Elpis);
        Assert.Null(g.Owner);
        Assert.Equal("24,26", g.RankCandidates);
        var none = OwnerInference.Guess(961, null, null, Night(), "Me@W", null, Elpis);
        Assert.Null(none.Owner);
        Assert.Null(none.Rank);
    }
}

public class LootTextTests
{
    [Theory]
    [InlineData("You obtain 3 ", "", false, 3)]
    [InlineData("You obtain a ", "", false, 1)]
    [InlineData("PlayerA obtains 2,000 ", "", false, 2000)]
    [InlineData("You obtain ", "grade 5 tincture", false, 1)] // a number in the item name is not a count
    [InlineData("", "を3個手に入れた。", true, 3)]
    [InlineData("", "を手に入れた。", true, 1)]
    public void QuantityComesFromBesideTheLink(string before, string after, bool jp, int qty) => Assert.Equal(qty, LootText.Quantity(before, after, jp));
}

/// <summary>The real 2026-12-21 night (anonymised fixture: ids, parameters, zones and link positions only) replayed through the tracker.</summary>
public sealed class TrackerReplayTests : IDisposable
{
    private readonly string dir = Path.Combine(Path.GetTempPath(), "mp14-tracker-" + Guid.NewGuid().ToString("N"));
    private readonly HistoryStore store;

    public TrackerReplayTests()
    {
        Directory.CreateDirectory(dir);
        store = new HistoryStore(Path.Combine(dir, "history.db"));
    }

    public void Dispose()
    {
        store.Dispose();
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
    }

    internal static Tracker NewTracker(ITrackerStore s, SpotIndex? spots = null) =>
        new(s, new TrackerOptions(), () => spots, item => item == 39591 ? 24u : null, ic => ic == 55011 ? 909u : null);

    internal static void Replay(Tracker tr, string path, Func<DateTimeOffset, (float X, float Z)?>? positionAt = null)
    {
        uint territory = 129;
        foreach (var line in File.ReadLines(path))
        {
            using var doc = JsonDocument.Parse(line);
            var r = doc.RootElement;
            var t = DateTimeOffset.Parse(r.GetProperty("utc").GetString()!);
            territory = r.GetProperty("territory").GetUInt32();
            switch (r.GetProperty("kind").GetString())
            {
                case "chat":
                    var ml = r.GetProperty("mapLink");
                    tr.LinkPosted(new MapLinkEntry(0, r.GetProperty("player").GetString() + "@W", ml.GetProperty("territory").GetUInt32(),
                        ml.GetProperty("map").GetUInt32(), ml.GetProperty("rawX").GetInt32() / 1000f, ml.GetProperty("rawY").GetInt32() / 1000f, t));
                    break;
                case "log":
                    var id = r.GetProperty("id").GetUInt32();
                    var p = r.GetProperty("params").EnumerateArray().Select(e => e.GetUInt32()).ToList();
                    var s = LogSignals.Parse(id, p)!;
                    switch (s.Kind)
                    {
                        case SignalKind.CofferFound or SignalKind.PortalFound:
                            var pos = positionAt?.Invoke(t);
                            tr.CofferFound(t, territory, pos?.X, pos?.Z, s.Kind == SignalKind.PortalFound, null);
                            break;
                        case SignalKind.PortalAppeared: tr.PortalAppeared(t, s.Arg, territory); break;
                        case SignalKind.MapCrumbled: tr.MapCrumbled(t, s.Arg, territory); break;
                        default: tr.Signal(t, s); break;
                    }
                    break;
                case "duty-started": tr.DutyEntered(t, r.GetProperty("dutyCfc").GetUInt32()); break;
                case "duty-completed": tr.DutyCompleted(t); break;
                case "territory":
                    var to = r.GetProperty("to").GetUInt32();
                    if (tr.Run is { Duty: { } d } && d.TerritoryId != to) tr.LeftDuty(t);
                    break;
            }
            tr.Tick(t);
        }
    }

    private static string Fixture => Path.Combine(AppContext.BaseDirectory, "Fixtures", "night-2026-12-21.jsonl");

    private Tracker ReplayNight()
    {
        var tr = NewTracker(store);
        tr.Me = "Me@W";
        tr.Party(DateTimeOffset.Parse("2026-12-21T08:27:37Z"), ["MemberA@W", "MemberB@W", "MemberC@W"]);
        Replay(tr, Fixture);
        return tr;
    }

    [Fact]
    public void TheNightGivesThreeMapsTwoPortalsAndTwoRuns()
    {
        var tr = ReplayNight();
        var session = Assert.Single(store.Sessions());
        Assert.Null(session.End);
        var maps = store.Maps();
        Assert.Equal(3, maps.Count);
        Assert.Equal([true, true, false], maps.Select(m => m.Portal));
        Assert.Equal([909u, 909u], maps.Where(m => m.Portal).Select(m => m.DutyCfc!.Value));

        var runs = store.Runs();
        Assert.Equal(2, runs.Count);
        Assert.Equal((maps[0].Id, 4, false, true, 24100L), (runs[0].MapId!.Value, runs[0].StageReached, runs[0].Cleared, runs[0].Failed, runs[0].Gil));
        Assert.Equal((maps[1].Id, 5, true, false, 118000L), (runs[1].MapId!.Value, runs[1].StageReached, runs[1].Cleared, runs[1].Failed, runs[1].Gil));
        Assert.All(runs, r => Assert.NotNull(r.End));
        Assert.Null(tr.Run);

        var sum = RunStats.Summarise(maps, runs, store.Loot());
        Assert.Equal(new Rate(2, 3), sum.All.PortalRate);
        Assert.Equal(new Rate(1, 2), sum.All.FinalRate);
        Assert.Equal(new Rate(1, 2), sum.All.ClearRate);
        Assert.Equal(148960, sum.Gil); // 6,860 from the two field coffers + 24,100 + 118,000 in the dungeons
    }

    [Fact]
    public void CheckpointsAndLootRowsMatchTheNight()
    {
        ReplayNight();
        var runs = store.Runs();
        var c1 = store.Checkpoints(runs[0].Id);
        var c2 = store.Checkpoints(runs[1].Id);
        Assert.Equal(4, c1.Count(c => c.Kind == CheckpointKind.Summon));
        Assert.Equal(3, c1.Count(c => c.Kind == CheckpointKind.Cleared));
        Assert.Equal(1, c1.Count(c => c.Kind == CheckpointKind.Failed));
        Assert.Equal(SummonTier.Failed, c1.Last(c => c.Kind == CheckpointKind.Summon).Tier);
        Assert.Equal(6, c2.Count(c => c.Kind == CheckpointKind.Summon));
        Assert.Equal(1, c2.Count(c => c.Saved));
        Assert.Equal(5, c2.Count(c => c.Kind == CheckpointKind.Cleared));
        Assert.Equal(1, c2.Count(c => c.Kind == CheckpointKind.Completed));

        var loot = store.Loot();
        Assert.Equal(184, loot.Where(l => l.ItemId == 28).Sum(l => l.Quantity)); // poetics: 30 field + 54 + 100
        Assert.Equal(4, loot.Count(l => l.Dropped));
        Assert.All(loot.Where(l => l.ItemId == 1), l => Assert.True(l.Mine));
    }

    [Fact]
    public void LinksArePerPlayerAndTheSecondLinkReplacesTheFirst()
    {
        var tr = ReplayNight();
        Assert.Equal(4, tr.Links.Snapshot.Count);
        Assert.Equal(-232.417f, tr.Links.Of("MemberA@W")!.X, 3);
        Assert.Equal(5, store.Links(DateTimeOffset.MinValue).Count);
    }

    [Fact]
    public void WithPositionsTheOwnersFollowTheLinksAndTheirLinksClear()
    {
        // Where each coffer was dug is not in the probe; put the digger at the spot of the link that was used.
        var spots = new Dictionary<int, (float, float)> { [0] = (286f, 143f), [1] = (54f, 158f), [2] = (-231f, 478f) };
        var i = 0;
        var tr = NewTracker(store);
        tr.Me = "Me@W";
        tr.Party(DateTimeOffset.Parse("2026-12-21T08:27:37Z"), ["MemberA@W", "MemberB@W", "MemberC@W"]);
        Replay(tr, Fixture, _ => spots[i++]);
        var maps = store.Maps();
        Assert.Equal(["Me@W", "MemberA@W", "MemberA@W"], maps.Select(m => m.Owner!));
        Assert.All(maps, m => Assert.True(m.OwnerInferred));
        Assert.Null(tr.Links.Of("Me@W")); // cleared once the map was recorded
        Assert.Equal(["MemberB@W", "MemberC@W"], tr.Links.Snapshot.Select(l => l.Player).Order());
        Assert.Equal("Me@W", store.Runs()[0].Owner);
    }

    [Fact]
    public void ReloadMidRunPicksTheRunUpAgain()
    {
        var tr = NewTracker(store);
        var t = DateTimeOffset.Parse("2026-12-21T08:28:20Z");
        tr.CofferFound(t, 961, null, null, false, null);
        tr.PortalAppeared(t.AddSeconds(26), 55011, 961);
        tr.DutyEntered(t.AddMinutes(1), 909);
        tr.Signal(t.AddMinutes(2), LogSignals.Parse(9366, [0])!);

        var again = NewTracker(store);
        again.Restore(t.AddMinutes(3), 909);
        again.DutyEntered(t.AddMinutes(3), 909);
        Assert.Single(store.Runs());
        Assert.Equal(2, again.Stage.Stage);
        again.Signal(t.AddMinutes(4), LogSignals.Parse(9366, [0])!);
        Assert.Equal(3, store.Runs().Single().StageReached);
    }

    [Fact]
    public void ReloadOutsideTheDungeonClosesTheRunAndAnIdleNightEnds()
    {
        var tr = NewTracker(store);
        var t = DateTimeOffset.Parse("2026-12-21T08:28:20Z");
        tr.CofferFound(t, 961, null, null, false, null);
        tr.DutyEntered(t.AddMinutes(1), 909);

        var again = NewTracker(store);
        again.Restore(t.AddMinutes(30), 0);
        Assert.NotNull(store.Runs().Single().End);
        Assert.NotNull(again.Session);
        again.Tick(t.AddHours(3));
        Assert.Null(again.Session);
        Assert.NotNull(store.Sessions().Single().End);
    }

    [Fact]
    public void OneMapFeedsOneRunOnly()
    {
        var tr = NewTracker(store);
        var t = DateTimeOffset.Parse("2026-12-21T08:28:20Z");
        var map = tr.CofferFound(t, 961, null, null, false, null);
        tr.DutyEntered(t.AddMinutes(1), 909);
        tr.LeftDuty(t.AddMinutes(3));
        tr.DutyEntered(t.AddMinutes(5), 909); // another portal within 10 min whose coffer was not seen
        var runs = store.Runs();
        Assert.Equal(map.Id, runs[0].MapId);
        Assert.Null(runs[1].MapId);
    }

    [Fact]
    public void CrumbleMakesTheMapYoursWithItsExactGrade()
    {
        var tr = NewTracker(store);
        tr.Me = "Me@W";
        var t = DateTimeOffset.Parse("2026-12-21T09:00:00Z");
        tr.CofferFound(t, 961, null, null, false, null);
        tr.MapCrumbled(t.AddSeconds(2), 39591, 961);
        var m = store.Maps().Single();
        Assert.Equal(("Me@W", false, 24u, false, true), (m.Owner!, m.OwnerInferred, m.Rank!.Value, m.RankInferred, m.Deciphered));

        // Crumble with no coffer line after it: still one of your maps once the window passes.
        tr.MapCrumbled(t.AddMinutes(5), 39591, 961);
        tr.Tick(t.AddMinutes(5).AddSeconds(20));
        Assert.Equal(2, store.Maps().Count);
    }

    [Fact]
    public void YourMapStillInYourBagHandsTheCofferBack()
    {
        var tr = NewTracker(store);
        tr.Me = "Me@W";
        var t = DateTimeOffset.Parse("2026-12-21T09:00:00Z");
        tr.LinkPosted(new MapLinkEntry(0, "MemberA@W", 961, 700, 286f, 142f, t));
        var mine = new MyMapInfo(24, 961, 286.7f, 142.8f);
        var map = tr.CofferFound(t.AddSeconds(30), 961, 287f, 143f, false, mine);
        Assert.Equal("Me@W", map.Owner); // same spot as MemberA's: yours first
        tr.ConfirmMyMap(map.Id, mine); // ...but you still hold it
        Assert.Equal("MemberA@W", store.Maps().Single().Owner);
    }

    [Fact]
    public void ManualEditsAndCurrencyDuplicates()
    {
        var tr = NewTracker(store);
        tr.Me = "Me@W";
        var t = DateTimeOffset.Parse("2026-12-21T09:00:00Z");
        var m = tr.AddManualMap(t, null, 961);
        tr.Reassign(m, "MemberB@W");
        tr.SetPortal(store.Maps().Single(), true);
        var stored = store.Maps().Single();
        Assert.Equal(("MemberB@W", false, true, true), (stored.Owner!, stored.OwnerInferred, stored.Portal, stored.Manual));
        tr.Delete(stored);
        Assert.Empty(store.Maps());
        Assert.Single(store.Maps(includeDeleted: true));

        // The same tomestones arrive as a LogMessage and as a chat loot line: counted once.
        var c = tr.CofferFound(t.AddMinutes(1), 961, null, null, false, null);
        tr.Signal(t.AddMinutes(1).AddSeconds(25), LogSignals.Parse(2164, [15, 28])!);
        tr.Loot(t.AddMinutes(1).AddSeconds(25.1), null, true, 28, false, 15);
        tr.Loot(t.AddMinutes(1).AddSeconds(25.2), "MemberB@W", false, 5111, false, 2);
        var loot = store.Loot();
        Assert.Equal(2, loot.Count);
        Assert.All(loot, l => Assert.Equal(c.Id, l.MapId));
        // Loot long after a coffer and outside a dungeon is not map loot.
        tr.Loot(t.AddHours(1), null, true, 5111, false, 1);
        Assert.Equal(2, store.Loot().Count);
    }
}
