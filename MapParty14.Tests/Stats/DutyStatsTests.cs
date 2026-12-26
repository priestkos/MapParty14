using MapParty14.Core;
using Xunit;

namespace MapParty14.Tests;

/// <summary>The real map night of 2026-12-21 (Shifting Gymnasion Agonon, CFC 909), anonymised, plus helpers.</summary>
internal static class Night
{
    public const uint Gymnasion = 909;
    public const uint Excitatron = 819;
    public static readonly DateTimeOffset T0 = new(2026, 12, 21, 14, 0, 0, TimeSpan.Zero);
    public static DateTimeOffset At(int minutes) => T0.AddMinutes(minutes);
    public static TreasureDuty Duty(uint cfc) => TreasureDuties.FromCfc(cfc)!;

    public static RunEntry Run(long id, int start, int stage, bool cleared = false, bool failed = false, bool wiped = false,
        uint cfc = Gymnasion, long? map = null, long session = 1, long gil = 0, string? owner = null) =>
        new(id, map, session, cfc, At(start), At(start + 10), stage, wiped, gil, cleared, failed, owner);

    public static CheckpointEntry Summon(long id, long run, int stage, SummonTier tier, bool saved = false) =>
        new(id, run, At(0), stage, CheckpointKind.Summon, tier, 0, saved);

    public static LootEntry Gil(long id, long? run, int qty, bool mine = true, bool dropped = false, long? map = null, long session = 1, int minute = 0) =>
        new(id, session, map, run, At(minute), 1, false, qty, mine ? "Me@W" : "MemberA@W", mine, dropped);

    public static MapEntry Map(long id, int minute, string? owner = "Me@W", uint rank = 17, uint territory = 1190,
        string? candidates = null, bool deleted = false, long session = 1) =>
        new(id, session, At(minute), owner, false, rank, false, territory, true, true, true, null, Gymnasion, candidates, null, null, deleted);

    /// <summary>
    /// Run 1: reached stage 4, summons greater, greater, elder, then the invocation failed (devoured); 24,100 gil.
    /// Run 2: summons lesser, lesser, elder, elder, a failed invocation saved by an elder; cleared stage 5; 118,000 gil.
    /// </summary>
    public static HistoryData Real()
    {
        var sessions = new[] { new SessionEntry(1, At(-5), At(60), "Map night", "Me@W") };
        var maps = new[] { Map(1, 0, "Me@W"), Map(2, 20, "MemberA@W") };
        var runs = new[]
        {
            Run(1, 1, 4, failed: true, map: 1, gil: 24_100, owner: "Me@W"),
            Run(2, 21, 5, cleared: true, map: 2, gil: 118_000, owner: "MemberA@W"),
        };
        var cps = new[]
        {
            Summon(1, 1, 1, SummonTier.Greater), Summon(2, 1, 2, SummonTier.Greater), Summon(3, 1, 3, SummonTier.Elder),
            Summon(4, 1, 4, SummonTier.Failed), new CheckpointEntry(5, 1, At(9), 4, CheckpointKind.Failed),
            Summon(6, 2, 1, SummonTier.Lesser), Summon(7, 2, 2, SummonTier.Lesser), Summon(8, 2, 3, SummonTier.Elder),
            Summon(9, 2, 4, SummonTier.Elder), Summon(10, 2, 5, SummonTier.Failed), Summon(11, 2, 5, SummonTier.Elder, saved: true),
            new CheckpointEntry(12, 2, At(30), 5, CheckpointKind.Completed),
        };
        var loot = new[]
        {
            Gil(1, 1, 24_100, map: 1), Gil(2, 2, 118_000, map: 2),
            new LootEntry(3, 1, 2, 2, At(29), 22_500, false, 1, "MemberA@W", false), // a party member's item
        };
        var members = new[]
        {
            new MemberEntry(1, "Me@W", At(-5), At(60)), new MemberEntry(1, "MemberA@W", At(-5), At(60)),
            new MemberEntry(1, "MemberB@W", At(-5), At(60)),
        };
        return new HistoryData(sessions, maps, runs, cps, loot, members);
    }
}

public class DutyStatsTests
{
    private static DutyStat RealStat() => DutyStats.All(Night.Real()).Single();

    [Fact]
    public void RealNightCountsRunsClearsFinalsAndFailures()
    {
        var s = RealStat();
        Assert.Equal(909u, s.Duty.ContentFinderConditionId);
        Assert.Equal(2, s.Runs);
        Assert.Equal(1, s.Clears);
        Assert.Equal("50 % (1/2)", s.ClearRate.Text);
        Assert.Equal(1, s.FinalRooms);
        Assert.Equal(new Rate(1, 2), s.FinalRate);
        Assert.Equal(1, s.Failed);
        Assert.Equal(0, s.Wipes);
    }

    [Fact]
    public void RealNightStagesFromTotalAndFromPrevious()
    {
        var st = RealStat().Stages;
        Assert.Equal([2, 3, 4, 5], st.Select(x => x.Stage));
        Assert.Equal([2, 2, 2, 1], st.Select(x => x.Reached));
        Assert.Equal(new Rate(1, 2), st[3].FromTotal);
        Assert.Equal(new Rate(1, 2), st[3].FromPrevious);
        Assert.Equal(new Rate(2, 2), st[0].FromPrevious); // stage 2 is out of all runs
        Assert.Equal([0, 0, 0, 1], st.Select(x => x.EndedBefore)); // run 1 stopped at stage 4
    }

    [Fact]
    public void FromPreviousDiffersFromFromTotalWhenRunsDropOff()
    {
        // Excitatron (doors, 5): 4 runs reaching 1, 2, 3, 5.
        var runs = new[] { Night.Run(1, 0, 1, cfc: 819), Night.Run(2, 10, 2, cfc: 819), Night.Run(3, 20, 3, cfc: 819), Night.Run(4, 30, 5, cleared: true, cfc: 819) };
        var st = DutyStats.For(Night.Duty(819), runs, []).Stages;
        Assert.Equal([3, 2, 1, 1], st.Select(x => x.Reached));
        Assert.Equal(new Rate(3, 4), st[0].FromPrevious);
        Assert.Equal(new Rate(2, 3), st[1].FromPrevious);
        Assert.Equal(new Rate(1, 2), st[2].FromPrevious);
        Assert.Equal(new Rate(1, 1), st[3].FromPrevious);
        Assert.Equal(new Rate(1, 4), st[3].FromTotal);
        Assert.Equal([1, 1, 1, 0], st.Select(x => x.EndedBefore));
    }

    [Fact]
    public void FromPreviousIsEmptyAfterAStageNobodyReached()
    {
        var st = DutyStats.For(Night.Duty(819), [Night.Run(1, 0, 2, cfc: 819)], []).Stages;
        Assert.Equal(new Rate(0, 1), st[1].FromPrevious); // stage 3 out of the 1 run at stage 2
        Assert.Null(st[2].FromPrevious.Value);              // stage 4 out of 0 runs at stage 3
        Assert.Equal("–", st[3].FromPrevious.Text);
    }

    [Fact]
    public void RealNightClearSequence()
    {
        var s = RealStat();
        Assert.Equal([2], s.ClearSequence);
        Assert.Equal(0, s.RunsSinceLastClear);
    }

    [Fact]
    public void ClearSequenceCountsRunsSincePreviousClearIncludingTheClearingRunInStartOrder()
    {
        // By start time: miss, clear, clear, miss, miss, miss, clear, miss, miss; ids count down so id order is wrong.
        var cleared = new[] { false, true, true, false, false, false, true, false, false };
        var runs = cleared.Select((c, i) => Night.Run(100 - i, i * 10, c ? 5 : 3, cleared: c)).Reverse().ToList();
        var s = DutyStats.For(Night.Duty(909), runs, []);
        Assert.Equal([2, 1, 4], s.ClearSequence);
        Assert.Equal(2, s.RunsSinceLastClear);
        Assert.Equal(3, s.Clears);
    }

    [Fact]
    public void RunsSinceLastClearIsAllRunsWithoutAClear()
    {
        var s = DutyStats.For(Night.Duty(909), [Night.Run(1, 0, 3), Night.Run(2, 10, 4, wiped: true), Night.Run(3, 20, 2, failed: true)], []);
        Assert.Empty(s.ClearSequence);
        Assert.Equal(3, s.RunsSinceLastClear);
        Assert.Equal(1, s.Wipes);
        Assert.Equal(1, s.Failed);
        Assert.Equal(new Rate(0, 3), s.ClearRate);
    }

    [Fact]
    public void RealNightSummonsAndSaves()
    {
        var s = RealStat();
        Assert.Equal(
            [new SummonStat(SummonTier.Lesser, 2, 0), new SummonStat(SummonTier.Greater, 2, 0), new SummonStat(SummonTier.Elder, 4, 1), new SummonStat(SummonTier.Failed, 2, 0)],
            s.Summons);
        Assert.Equal(1, s.Saves);
        Assert.Equal(0, s.Abominations);
        Assert.Equal(0, s.CircleShifts);
        Assert.Equal(0, s.FeverDreams);
    }

    [Fact]
    public void AbominationsShiftsAndFeverDreams()
    {
        var runs = new[] { Night.Run(1, 0, 5, cleared: true), Night.Run(2, 10, 5, cleared: true, cfc: 1060) };
        var cps = new[]
        {
            Night.Summon(1, 1, 1, SummonTier.Abomination), Night.Summon(2, 1, 2, SummonTier.Shift), Night.Summon(3, 1, 3, SummonTier.Shift),
            Night.Summon(4, 2, 1, SummonTier.Final), new CheckpointEntry(5, 2, Night.At(12), 2, CheckpointKind.Fever),
            new CheckpointEntry(6, 2, Night.At(13), 2, CheckpointKind.FeverEnd), new CheckpointEntry(7, 2, Night.At(14), 3, CheckpointKind.Fever),
            new CheckpointEntry(8, 1, Night.At(5), 2, CheckpointKind.Summon), // tier None: not a summon count
        };
        var roulette = DutyStats.For(Night.Duty(909), runs, cps);
        Assert.Equal(1, roulette.Abominations);
        Assert.Equal(2, roulette.CircleShifts);
        Assert.Equal(0, roulette.FeverDreams);
        Assert.DoesNotContain(roulette.Summons, x => x.Tier == SummonTier.None);
        var slots = DutyStats.For(Night.Duty(1060), runs, cps);
        Assert.Equal(1, slots.Runs);
        Assert.Equal(2, slots.FeverDreams);
        Assert.Equal([new SummonStat(SummonTier.Final, 1, 0)], slots.Summons);
    }

    [Fact]
    public void GilFromLootIsMineObtainedGilOnTheDutysRunsOnly()
    {
        Assert.Equal(142_100, RealStat().Gil);
        var runs = new[] { Night.Run(1, 0, 4, gil: 999), Night.Run(2, 10, 2, cfc: 819) };
        var loot = new[]
        {
            Night.Gil(1, 1, 24_100),
            Night.Gil(2, 1, 5_000, mine: false),     // someone else's
            Night.Gil(3, 1, 7_000, dropped: true),   // listed, not obtained
            Night.Gil(4, null, 3_000, map: 1),       // coffer gil, not the duty's
            Night.Gil(5, 2, 8_000),                  // another duty
            new LootEntry(6, 1, null, 1, Night.At(5), 2, false, 400, "Me@W", true), // fire shard, not gil
        };
        Assert.Equal(24_100, DutyStats.For(Night.Duty(909), runs, [], loot).Gil);
        Assert.Equal(999, DutyStats.For(Night.Duty(909), runs, []).Gil); // no loot given: the runs' gil
    }

    [Fact]
    public void ForIgnoresOtherDutiesAndTheirCheckpoints()
    {
        var s = DutyStats.For(Night.Duty(819), Night.Real().Runs, Night.Real().Checkpoints, Night.Real().Loot);
        Assert.Equal(0, s.Runs);
        Assert.Empty(s.Summons);
        Assert.Equal(0, s.Gil);
    }

    [Fact]
    public void EmptyInputGivesEmptyRatesAndNoCards()
    {
        Assert.Empty(DutyStats.All(HistoryData.Empty));
        foreach (var duty in TreasureDuties.All)
        {
            var s = DutyStats.For(duty, [], []);
            Assert.Equal(0, s.Runs);
            Assert.Null(s.ClearRate.Value);
            Assert.Null(s.FinalRate.Value);
            Assert.Empty(s.ClearSequence);
            Assert.Equal(0, s.RunsSinceLastClear);
            Assert.Equal(duty.Stages - 1, s.Stages.Count);
            Assert.All(s.Stages, x => { Assert.Null(x.FromTotal.Value); Assert.Null(x.FromPrevious.Value); });
            Assert.Empty(s.Summons);
            Assert.Equal(0, s.Gil);
        }
    }

    [Fact]
    public void AllGivesOneCardPerDutyWithRunsInDutyOrder()
    {
        var runs = new[] { Night.Run(1, 0, 3, cfc: 1060), Night.Run(2, 10, 3, cfc: 179), Night.Run(3, 20, 3, cfc: 909), Night.Run(4, 30, 2, cfc: 12345) };
        var all = DutyStats.All(HistoryData.Empty with { Runs = runs });
        Assert.Equal([179u, 909u, 1060u], all.Select(x => x.Duty.ContentFinderConditionId));
        Assert.Equal(6, all[0].Stages.Count); // Aquapolis: 7 stages, listed from 2
    }
}

public class StatsFilterTests
{
    private static readonly HistoryData Real = Night.Real();

    /// <summary>Two sessions on two characters, maps in two zones and grades, a deleted map, runs of two duties.</summary>
    private static HistoryData Wide()
    {
        var sessions = new[]
        {
            new SessionEntry(1, Night.At(0), Night.At(100), "Night 1", "Me@W"),
            new SessionEntry(2, Night.At(200), Night.At(300), "Night 2", "Alt@W"),
            new SessionEntry(3, Night.At(400), null, "Old night", null),
            new SessionEntry(4, Night.At(500), Night.At(600), "Solo", "Me@W"),
        };
        var maps = new[]
        {
            Night.Map(1, 10, "Me@W", 17, 1190, session: 1),
            Night.Map(2, 20, "MemberA@W", 14, 1190, session: 1),
            Night.Map(3, 210, "Alt@W", 16, 961, "16,18", session: 2),
            Night.Map(4, 220, "Me@W", 17, 961, deleted: true, session: 2),
            Night.Map(5, 410, "Me@W", 17, 1190, session: 3),
            Night.Map(6, 510, "Me@W", 17, 1190, session: 4),
        };
        var runs = new[]
        {
            Night.Run(1, 11, 5, cleared: true, map: 1, session: 1, owner: "Me@W"),
            Night.Run(2, 21, 3, failed: true, map: 2, session: 1, owner: "MemberA@W"),
            Night.Run(3, 211, 2, cfc: 819, map: 3, session: 2, owner: "Alt@W"),
            Night.Run(4, 221, 4, map: 4, session: 2),            // owner from its (deleted) map
            Night.Run(5, 411, 5, cleared: true, session: 3),     // no map known
            Night.Run(6, 511, 2, map: 6, session: 4, owner: "Me@W"),
        };
        var cps = runs.Select(r => Night.Summon(r.Id, r.Id, 1, SummonTier.Lesser)).ToArray();
        var loot = new[]
        {
            Night.Gil(1, 1, 50_000, map: 1, session: 1, minute: 15),
            Night.Gil(2, null, 2_000, map: 2, session: 1, minute: 20),       // coffer of map 2
            Night.Gil(3, 3, 9_000, dropped: true, map: 3, session: 2),      // listed only
            Night.Gil(4, null, 1_000, map: 4, session: 2, minute: 220),     // coffer of the deleted map
            Night.Gil(5, null, 500, session: 3, minute: 405),               // session-only row
        };
        var members = new[]
        {
            new MemberEntry(1, "Me@W", Night.At(0), Night.At(100)), new MemberEntry(1, "MemberA@W", Night.At(0), Night.At(100)),
            new MemberEntry(2, "Alt@W", Night.At(200), Night.At(300)), new MemberEntry(2, "MemberB@W", Night.At(200), Night.At(300)),
            new MemberEntry(3, "MemberA@W", Night.At(400), Night.At(450)),
            new MemberEntry(4, "Me@W", Night.At(500), Night.At(600)),
        };
        return new HistoryData(sessions, maps, runs, cps, loot, members);
    }

    private static long[] MapIds(HistoryData d) => d.Maps.Select(m => m.Id).ToArray();
    private static long[] RunIds(HistoryData d) => d.Runs.Select(r => r.Id).ToArray();

    [Fact]
    public void EmptyFilterIsEmptyAndOnlyDropsDeletedMaps()
    {
        var f = new StatsFilter();
        Assert.True(f.IsEmpty);
        var d = f.Apply(Wide());
        Assert.Equal([1, 2, 3, 5, 6], MapIds(d));
        Assert.Equal([1, 2, 3, 4, 5, 6], RunIds(d));   // the deleted map's run still counts
        Assert.Equal(4, d.Sessions.Count);
        Assert.Equal(6, d.Checkpoints.Count);
        Assert.DoesNotContain(d.Loot, l => l.Id == 4); // loot of the deleted map goes with it
        Assert.Equal(Real.Runs, new StatsFilter().Apply(Real).Runs);
    }

    [Fact]
    public void EmptyHistoryStaysEmpty()
    {
        var d = new StatsFilter { Duties = new HashSet<uint> { 909 }, Owner = "Me", SoloOnly = true, MustHaveLoot = true }.Apply(HistoryData.Empty);
        Assert.Empty(d.Sessions); Assert.Empty(d.Maps); Assert.Empty(d.Runs); Assert.Empty(d.Checkpoints); Assert.Empty(d.Loot); Assert.Empty(d.Members);
    }

    [Fact]
    public void AnySetConditionMakesTheFilterNonEmpty()
    {
        StatsFilter[] set =
        [
            new() { From = Night.T0 }, new() { To = Night.T0 }, new() { Duties = new HashSet<uint>() }, new() { Zones = new HashSet<uint>() },
            new() { Ranks = new HashSet<uint>() }, new() { RunsFollowMaps = true }, new() { Owner = "Me" }, new() { WithMembers = ["MemberA"] },
            new() { SoloOnly = true }, new() { ClearedOnly = true }, new() { MustHaveLoot = true }, new() { IncludeDeleted = true },
            new() { Character = "Me@W" },
        ];
        Assert.All(set, f => Assert.False(f.IsEmpty));
        Assert.True(new StatsFilter { Owner = "  ", WithMembers = [" "], Character = "", IncludeUnknownCharacter = false }.IsEmpty);
    }

    [Fact]
    public void TimeRangeIsFromInclusiveToExclusiveOnMapTimeAndRunStart()
    {
        var d = new StatsFilter { From = Night.At(20), To = Night.At(211) }.Apply(Wide());
        Assert.Equal([2, 3], MapIds(d));        // maps at 20 and 210
        Assert.Equal([2], RunIds(d));           // run 3 starts at 211: excluded
        Assert.Equal([1, 2], d.Sessions.Select(s => s.Id));
        Assert.Equal([2L], d.Loot.Select(l => l.Id)); // map 2's coffer; run 1's gil went with run 1
    }

    [Fact]
    public void SessionOnlyLootFollowsTheTimeRange()
    {
        Assert.Contains(new StatsFilter { From = Night.At(402) }.Apply(Wide()).Loot, l => l.Id == 5);
        Assert.DoesNotContain(new StatsFilter { From = Night.At(406) }.Apply(Wide()).Loot, l => l.Id == 5);
        Assert.Contains(new StatsFilter { From = Night.At(406) }.Apply(Wide()).Sessions, s => s.Id == 3); // open session overlaps
    }

    [Fact]
    public void DutyFilterNarrowsRunsAndTheirCheckpointsButNotMaps()
    {
        var d = new StatsFilter { Duties = new HashSet<uint> { 819 } }.Apply(Wide());
        Assert.Equal([3], RunIds(d));
        Assert.Equal([3L], d.Checkpoints.Select(c => c.RunId));
        Assert.Equal([1, 2, 3, 5, 6], MapIds(d));
        Assert.DoesNotContain(d.Loot, l => l.Id == 1); // run 1's gil follows run 1
        Assert.Contains(d.Loot, l => l.Id == 2);       // map 2's coffer stays with map 2
    }

    [Fact]
    public void ZoneFilterNarrowsMapsOnlyUnlessRunsFollowMaps()
    {
        var zones = new HashSet<uint> { 961 };
        var mapsOnly = new StatsFilter { Zones = zones }.Apply(Wide());
        Assert.Equal([3], MapIds(mapsOnly));
        Assert.Equal(6, mapsOnly.Runs.Count);
        var follow = new StatsFilter { Zones = zones, RunsFollowMaps = true }.Apply(Wide());
        Assert.Equal([3, 4], RunIds(follow)); // run 4's map is deleted but in the zone; run 5 has no map
    }

    [Fact]
    public void RankFilterMatchesRankOrAnyCandidate()
    {
        Assert.Equal([2], MapIds(new StatsFilter { Ranks = new HashSet<uint> { MapRanks.Thief } }.Apply(Wide())));
        Assert.Equal([3], MapIds(new StatsFilter { Ranks = new HashSet<uint> { 18 } }.Apply(Wide()))); // candidate of "16,18"
        var follow = new StatsFilter { Ranks = new HashSet<uint> { 17 }, RunsFollowMaps = true, IncludeDeleted = true }.Apply(Wide());
        Assert.Equal([1, 4, 5, 6], MapIds(follow));
        Assert.Equal([1, 4, 6], RunIds(follow));
        var unknown = Wide() with { Maps = [Night.Map(9, 0) with { Rank = null }] };
        Assert.Empty(new StatsFilter { Ranks = new HashSet<uint> { 17 } }.Apply(unknown).Maps);
    }

    [Fact]
    public void OwnerMatchesMapsAndRunsBySameOrContainedText()
    {
        var d = new StatsFilter { Owner = "Me@W" }.Apply(Wide());
        Assert.Equal([1, 5, 6], MapIds(d));
        Assert.Equal([1, 4, 6], RunIds(d)); // run 4 has no owner: its map's owner counts; run 5 has neither
        Assert.Equal([2], RunIds(new StatsFilter { Owner = " membera " }.Apply(Wide())));
        Assert.Equal([2], RunIds(new StatsFilter { Owner = "MemberA" }.Apply(Real)));
        Assert.Equal([1, 2], RunIds(new StatsFilter { Owner = "Me" }.Apply(Real))); // contained text: "Me" matches "MemberA@W" too
    }

    [Fact]
    public void WithMembersNeedsEveryListedMemberInTheSession()
    {
        Assert.Equal([1, 2, 5], RunIds(new StatsFilter { WithMembers = ["MemberA@W"] }.Apply(Wide())));
        var both = new StatsFilter { WithMembers = ["MemberA", "Me@W"] }.Apply(Wide());
        Assert.Equal([1, 2], RunIds(both));
        Assert.Equal([1], both.Sessions.Select(s => s.Id));
        Assert.All(both.Members, m => Assert.Equal(1, m.SessionId));
        Assert.Empty(new StatsFilter { WithMembers = ["MemberC@W"] }.Apply(Real).Runs);
    }

    [Fact]
    public void SoloOnlyKeepsSessionsWithNobodyButTheCharacter()
    {
        var d = new StatsFilter { SoloOnly = true }.Apply(Wide());
        Assert.Equal([3, 4], d.Sessions.Select(s => s.Id)); // session 3: character unknown, one player listed
        Assert.Equal([5, 6], RunIds(d));
        Assert.Empty(new StatsFilter { SoloOnly = true }.Apply(Real).Runs);
    }

    [Fact]
    public void ClearedOnlyNarrowsRunsNotMaps()
    {
        var d = new StatsFilter { ClearedOnly = true }.Apply(Real);
        Assert.Equal([2], RunIds(d));
        Assert.Equal([1, 2], MapIds(d));
        Assert.Equal([2L, 2L, 2L, 2L, 2L, 2L, 2L], d.Checkpoints.Select(c => c.RunId));
        Assert.Equal(1, DutyStats.All(d).Single().Clears);
    }

    [Fact]
    public void MustHaveLootNeedsAnObtainedRowOnTheMapOrRun()
    {
        var d = new StatsFilter { MustHaveLoot = true }.Apply(Wide());
        Assert.Equal([1, 2], MapIds(d)); // map 3 has only a listed row, map 4 is deleted
        Assert.Equal([1], RunIds(d));
        Assert.Equal([1, 2, 4], MapIds(new StatsFilter { MustHaveLoot = true, IncludeDeleted = true }.Apply(Wide())));
    }

    [Fact]
    public void IncludeDeletedKeepsDeletedMapsAndTheirLoot()
    {
        var d = new StatsFilter { IncludeDeleted = true }.Apply(Wide());
        Assert.Equal([1, 2, 3, 4, 5, 6], MapIds(d));
        Assert.Contains(d.Loot, l => l.Id == 4);
    }

    [Fact]
    public void CharacterKeepsSessionsRecordedByItAndOptionallyUnknownOnes()
    {
        var withUnknown = new StatsFilter { Character = "Me@W" }.Apply(Wide());
        Assert.Equal([1, 3, 4], withUnknown.Sessions.Select(s => s.Id));
        Assert.Equal([1, 2, 5, 6], RunIds(withUnknown));
        var strict = new StatsFilter { Character = "Me", IncludeUnknownCharacter = false }.Apply(Wide()); // no world: Players.Same
        Assert.Equal([1, 4], strict.Sessions.Select(s => s.Id));
        Assert.Equal([1, 2, 6], RunIds(strict));
        Assert.DoesNotContain(new StatsFilter { Character = "Alt@X" }.Apply(Wide()).Runs, r => r.SessionId != 3);
    }

    [Fact]
    public void OrphanRowsPassOnlyWithoutSessionConditions()
    {
        var orphan = HistoryData.Empty with { Runs = [Night.Run(1, 0, 3, session: 77)] };
        Assert.Single(new StatsFilter { Duties = new HashSet<uint> { 909 } }.Apply(orphan).Runs);
        Assert.Empty(new StatsFilter { Character = "Me@W" }.Apply(orphan).Runs);
    }

    [Fact]
    public void ConditionsCombine()
    {
        var d = new StatsFilter { Character = "Me@W", IncludeUnknownCharacter = false, Owner = "Me@W", ClearedOnly = true }.Apply(Wide());
        Assert.Equal([1], RunIds(d));
        var stat = DutyStats.All(d).Single();
        Assert.Equal(new Rate(1, 1), stat.ClearRate);
        Assert.Equal(50_000, stat.Gil);
    }
}
