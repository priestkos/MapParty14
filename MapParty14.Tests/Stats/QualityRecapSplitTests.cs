using MapParty14.Core;
using Xunit;

namespace MapParty14.Tests;

public class DataQualityTests
{
    private static readonly DateTimeOffset Now = LootNight.T0.AddHours(4);

    [Fact]
    public void RealNightFlagsInferredOwnerAmbiguousGradeOnly()
    {
        var issues = DataQuality.Find(LootNight.Data, Now);
        Assert.Equal([IssueKind.OwnerInferred, IssueKind.GradeAmbiguous], issues.Select(i => i.Kind).Order());
        Assert.All(issues, i => Assert.Equal(2, i.MapId));
    }

    [Fact]
    public void EmptyHistoryHasNoIssues() => Assert.Empty(DataQuality.Find(HistoryData.Empty, Now));

    [Fact]
    public void EveryRuleFiresAndDeletedMapsAreIgnored()
    {
        var t = LootNight.T0;
        var maps = new List<MapEntry>
        {
            new(10, 1, t.AddMinutes(1), null, false, null, false, 1189, false, true, true),            // no owner, no grade, portal, no run
            new(11, 1, t.AddMinutes(2), null, false, null, false, 1189, false, true, true, Deleted: true), // ignored
        };
        var runs = new List<RunEntry>
        {
            new(20, null, 1, 909, t.AddMinutes(3), null, 2, false, 0),       // no map, open for 4 h - 3 min
            new(21, 11, 1, 909, t.AddMinutes(4), t.AddMinutes(9), 3, false, 0), // its map was deleted
            new(22, 10, 1, 909, Now.AddMinutes(-30), null, 1, false, 0),     // open but recent: not flagged
        };
        var d = HistoryData.Empty with { Maps = maps, Runs = runs };
        var issues = DataQuality.Find(d, Now);

        Assert.DoesNotContain(issues, i => i.MapId == 11 && i.RunId is null);
        Assert.Contains(issues, i => i is { Kind: IssueKind.OwnerUnknown, MapId: 10 });
        Assert.Contains(issues, i => i is { Kind: IssueKind.GradeUnknown, MapId: 10 });
        Assert.Contains(issues, i => i is { Kind: IssueKind.RunWithoutMap, RunId: 20, MapId: null });
        Assert.Contains(issues, i => i is { Kind: IssueKind.RunWithoutMap, RunId: 21, MapId: 11 });
        Assert.Contains(issues, i => i is { Kind: IssueKind.OpenRun, RunId: 20 });
        Assert.DoesNotContain(issues, i => i.RunId == 22);
        // map 10 has run 22, so its portal is accounted for
        Assert.DoesNotContain(issues, i => i.Kind == IssueKind.PortalWithoutRun);
        Assert.Equal(6 - 1, issues.Count);
        // newest first
        Assert.Equal(issues.Select(i => i.Time).OrderByDescending(x => x), issues.Select(i => i.Time));
    }

    [Fact]
    public void PortalWithoutRunAndOpenRunThreshold()
    {
        var t = LootNight.T0;
        var d = HistoryData.Empty with
        {
            Maps = [new(1, 1, t, LootNight.Me, false, 24, false, 1189, true, true, true)],
            Runs = [new(5, 99, 1, 909, Now.AddHours(-2), null, 1, false, 0)], // exactly 2 h: not yet "more than"
        };
        var issues = DataQuality.Find(d, Now);
        Assert.Contains(issues, i => i is { Kind: IssueKind.PortalWithoutRun, MapId: 1 });
        Assert.DoesNotContain(issues, i => i.Kind == IssueKind.OpenRun);
        Assert.Single(DataQuality.Find(d, Now.AddMinutes(1)), i => i.Kind == IssueKind.OpenRun);
    }
}

public class RecapTests
{
    private static string Rank(uint r) => r == 24 ? "Timeworn Br'aaxskin Map" : $"rank {r}";
    private static string Duty(uint c) => TreasureDuties.FromCfc(c)?.Name ?? $"duty {c}";

    [Fact]
    public void PlainRecapOfTheRealNight()
    {
        var text = Recap.Plain(LootNight.Session, LootNight.Data, Rank, Duty, Players.Name);
        Assert.Equal(
            "MapParty14 recap: Monday maps, 2026-12-21 14:30–17:40\n" +
            "Maps: 3 (Me 1, MemberA 1, MemberB 1; Timeworn Br'aaxskin Map 2, grade unsure 1)\n" +
            "Portals: 2, rate 67 % (2/3)\n" +
            "Runs: 2\n" +
            "- The Shifting Gymnasion Agonon: stage 4/5 failed, stage 5/5 cleared; final 50 % (1/2), clear 50 % (1/2)\n" +
            "Final room: 50 % (1/2)\n" +
            "Cleared: 50 % (1/2)\n" +
            "Your gil: 148,960\n", text);
    }

    [Fact]
    public void MarkdownRecapHasBothTables()
    {
        var md = Recap.Markdown(LootNight.Session, LootNight.Data, Rank, Duty, Players.Name);
        Assert.StartsWith("### MapParty14 recap: Monday maps, 2026-12-21 14:30–17:40\n\n| | |\n|---|---|\n", md);
        Assert.Contains("| Your gil | 148,960 |\n", md);
        Assert.Contains("| Portals | 2, rate 67 % (2/3) |\n", md);
        Assert.Contains("| Duty | Runs | Stages reached | Final | Cleared |\n", md);
        Assert.Contains("| The Shifting Gymnasion Agonon | 2 | 4/5 failed, 5/5 cleared | 50 % (1/2) | 50 % (1/2) |\n", md);
    }

    [Fact]
    public void MarkdownEscapesPipes()
    {
        var s = LootNight.Session with { Label = "a|b" };
        Assert.Contains("a\\|b", Recap.Markdown(s, LootNight.Data, Rank, Duty, Players.Name));
    }

    [Fact]
    public void OtherSessionsAndDeletedMapsAreLeftOut()
    {
        var d = LootNight.Data with
        {
            Maps = [.. LootNight.Maps, new(9, 1, LootNight.T0, LootNight.Me, false, 24, false, 1189, true, true, true, Deleted: true),
                new(10, 2, LootNight.T0, LootNight.Me, false, 24, false, 1189, true, true, true)],
            Loot = [.. LootNight.Loot, new(99, 2, null, null, LootNight.T0, 1, false, 5_000, LootNight.Me, true)],
        };
        var text = Recap.Plain(LootNight.Session, d, Rank, Duty, Players.Name);
        Assert.Contains("Maps: 3 (", text);
        Assert.Contains("Your gil: 148,960", text);
    }

    [Fact]
    public void EmptySessionShowsDashes()
    {
        var s = new SessionEntry(7, LootNight.T0, null, "");
        var text = Recap.Plain(s, HistoryData.Empty, Rank, Duty, Players.Name);
        Assert.Equal(
            "MapParty14 recap: Session 7, 2026-12-21 14:30\n" +
            "Maps: 0\nPortals: 0, rate –\nRuns: 0\nFinal room: –\nCleared: –\nYour gil: 0\n", text);
        Assert.DoesNotContain("| Duty |", Recap.Markdown(s, HistoryData.Empty, Rank, Duty, Players.Name));
    }
}

public class GilSplitTests
{
    [Fact]
    public void SplitsPricedItemValueEquallyAndReportsUnpriced()
    {
        var members = new[] { LootNight.Me, LootNight.A, LootNight.B };
        var (rows, unpriced) = GilSplit.Compute(LootNight.Loot, members, LootNight.Price);
        // Me: 37000 x1 (12,000) + HQ 37002 (no price) + poetics (no price); A: 37000 x1; B: 37001 x2 (7,000). Total 31,000.
        Assert.Equal(2, unpriced);
        Assert.Equal(
            [new SplitRow(LootNight.Me, 12_000, 10_333, 1_667), new SplitRow(LootNight.A, 12_000, 10_333, 1_667),
             new SplitRow(LootNight.B, 7_000, 10_333, -3_333)],
            rows);
        Assert.Equal(31_000 - 3 * 10_333, rows.Sum(r => r.Owes)); // the rounding remainder
    }

    [Fact]
    public void GilAndDroppedRowsAreNotSplit()
    {
        var t = LootNight.T0;
        var loot = new[]
        {
            new LootEntry(1, 1, null, null, t, 1, false, 50_000, LootNight.Me, true),
            new LootEntry(2, 1, null, null, t, 37000, false, 1, null, false, Dropped: true),
        };
        var (rows, unpriced) = GilSplit.Compute(loot, [LootNight.Me, LootNight.A], LootNight.Price);
        Assert.All(rows, r => Assert.Equal(0, r.LootValue));
        Assert.Equal(0, unpriced);
    }

    [Fact]
    public void UnlistedRecipientJoinsAndDuplicateMembersMerge()
    {
        var t = LootNight.T0;
        var loot = new[] { new LootEntry(1, 1, null, null, t, 37000, false, 1, "MemberC@W", false) };
        var (rows, _) = GilSplit.Compute(loot, [LootNight.Me, "Me", LootNight.A], LootNight.Price);
        Assert.Equal([LootNight.Me, LootNight.A, "MemberC@W"], rows.Select(r => r.Player));
        Assert.Equal(new SplitRow("MemberC@W", 12_000, 4_000, 8_000), rows[2]);
    }

    [Fact]
    public void MineWithoutRecipientGoesToMe()
    {
        var t = LootNight.T0;
        var loot = new[] { new LootEntry(1, 1, null, null, t, 37001, false, 2, null, true) };
        var (rows, _) = GilSplit.Compute(loot, [LootNight.A], LootNight.Price, me: LootNight.Me);
        Assert.Equal(7_000, rows.Single(r => r.Player == LootNight.Me).LootValue);
        Assert.Empty(GilSplit.Compute(loot, [], LootNight.Price).Rows); // no "me" given: skipped
    }

    [Fact]
    public void NothingGivesNothing()
    {
        var (rows, unpriced) = GilSplit.Compute([], [], LootNight.Price);
        Assert.Empty(rows);
        Assert.Equal(0, unpriced);
    }
}
