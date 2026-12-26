using System.Text.Json;
using MapParty14.Core;
using Xunit;

namespace MapParty14.Tests;

public class RateTests
{
    [Fact]
    public void EmptySampleHasNoValue()
    {
        Assert.Null(new Rate(0, 0).Value);
        Assert.Equal("–", new Rate(0, 0).Text);
    }

    [Theory]
    [InlineData(99, 205, "48 % (99/205)")]
    [InlineData(1, 2, "50 % (1/2)")]
    [InlineData(1, 3, "33 % (1/3)")]
    [InlineData(2, 3, "67 % (2/3)")]
    [InlineData(0, 4, "0 % (0/4)")]
    [InlineData(4, 4, "100 % (4/4)")]
    public void TextIsWholePercentWithSample(int hits, int of, string text) => Assert.Equal(text, new Rate(hits, of).Text);
}

public class RunStatsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 16, 20, 0, 0, TimeSpan.Zero);

    private static MapEntry Map(long id, uint? rank, bool portal, bool used = true, bool deciphered = false, string? owner = "Me") =>
        new(id, 1, T0, owner, false, rank, false, 400, deciphered, used, portal);

    private static RunEntry Run(long id, long? mapId, uint cfc, int stage) => new(id, mapId, 1, cfc, T0, T0.AddMinutes(10), stage, false, 1000);

    [Fact]
    public void PortalAndFinalRatesCountTheRightRows()
    {
        var maps = new[]
        {
            Map(1, 24, portal: true), Map(2, 24, portal: false), Map(3, 24, portal: true),
            Map(4, MapRanks.Thief, portal: true, deciphered: true), Map(5, MapRanks.Thief, portal: false, deciphered: true),
            Map(6, 24, portal: true, used: false), // deciphered but not dug yet: not opened, its portal flag ignored
        };
        var runs = new[]
        {
            Run(1, 1, 909, 5),  // Gymnasion final (5 stages)
            Run(2, 3, 909, 3),
            Run(3, 4, 276, 7),  // Hidden Canals final (7 stages) from a Thief's Map
            Run(4, null, 1060, 5), // run with no known map: in All only
        };
        var s = RunStats.Summarise(maps, runs);

        Assert.Equal(5, s.All.Used);
        Assert.Equal(3, s.All.Portals);
        Assert.Equal(new Rate(3, 5), s.All.PortalRate);
        Assert.Equal(4, s.All.Runs);
        Assert.Equal(3, s.All.FinalRooms);
        Assert.Equal(new Rate(3, 4), s.All.FinalRate);

        Assert.Equal(2, s.Thief.Deciphered);
        Assert.Equal(2, s.Thief.Used);
        Assert.Equal(1, s.Thief.Portals);
        Assert.Equal(new Rate(1, 2), s.Thief.PortalRate);
        Assert.Equal(1, s.Thief.Runs);
        Assert.Equal(1, s.Thief.FinalRooms);
        Assert.Equal(4000, s.Gil);
    }

    [Fact]
    public void DeletedMapsAreNotCounted()
    {
        var maps = new[] { Map(1, 24, portal: true), Map(2, 24, portal: false) with { Deleted = true } };
        var s = RunStats.Summarise(maps, []);
        Assert.Equal(1, s.All.Used);
        Assert.Equal(new Rate(1, 1), s.All.PortalRate);
    }

    [Fact]
    public void NothingRecordedGivesEmptyRates()
    {
        var s = RunStats.Summarise([], []);
        Assert.Equal(0, s.All.Used);
        Assert.Null(s.All.PortalRate.Value);
        Assert.Null(s.Thief.FinalRate.Value);
    }

    [Fact]
    public void FinalMeansTheDutysLastStage()
    {
        Assert.False(Run(1, null, 179, 6).ReachedFinal); // Aquapolis has 7
        Assert.True(Run(1, null, 179, 7).ReachedFinal);
        Assert.True(Run(1, null, 993, 5).ReachedFinal);
        Assert.False(Run(1, null, 12345, 99).ReachedFinal); // not a treasure duty
    }
}

public class DutyTableTests
{
    [Fact]
    public void TenDutiesWithUniqueIds()
    {
        Assert.Equal(10, TreasureDuties.All.Count);
        Assert.Equal(10, TreasureDuties.All.Select(d => d.ContentFinderConditionId).Distinct().Count());
        Assert.Equal(10, TreasureDuties.All.Select(d => d.TerritoryId).Distinct().Count());
        Assert.Equal(909u, TreasureDuties.FromTerritory(1123)!.ContentFinderConditionId);
        Assert.Null(TreasureDuties.FromCfc(0));
    }

    [Fact]
    public void AchievementTableCoversEveryDuty()
    {
        Assert.Equal(99, AchievementTable.All.Count);
        Assert.Equal(99, AchievementTable.All.Select(a => a.Id).Distinct().Count());
        Assert.Equal(19, AchievementTable.All.Count(a => a.Kind == AchievementKind.Dig));
        foreach (var d in TreasureDuties.All)
        {
            Assert.Equal(4, AchievementTable.All.Count(a => a.Kind == AchievementKind.Run && a.Arg == d.ContentFinderConditionId));
            Assert.Equal(4, AchievementTable.All.Count(a => a.Kind == AchievementKind.Final && a.Arg == d.ContentFinderConditionId));
        }
        Assert.All(AchievementTable.All.Where(a => a.Kind != AchievementKind.Dig), a => Assert.NotNull(TreasureDuties.FromCfc(a.Arg)));
    }

    [Fact]
    public void OwnCountUsesOnlyYourMapsForDig()
    {
        var t = DateTimeOffset.UnixEpoch;
        var maps = new[]
        {
            new MapEntry(1, 1, t, "Me", false, 24, false, 1, true, true, false),
            new MapEntry(2, 1, t, "Someone Else", false, 24, false, 1, false, true, false),
            new MapEntry(3, 1, t, "Me", false, 24, false, 1, true, false, false), // deciphered, not dug
        };
        var runs = new[] { new RunEntry(1, 1, 1, 909, t, t, 5, false, 0), new RunEntry(2, 2, 1, 909, t, t, 2, false, 0) };
        var dig = AchievementTable.All.First(a => a.Kind == AchievementKind.Dig && a.Arg == 24);
        Assert.Equal(1, AchievementTable.OwnCount(dig, maps, runs, "Me"));
        Assert.Equal(0, AchievementTable.OwnCount(dig, maps, runs, null));
        var run = AchievementTable.All.First(a => a.Kind == AchievementKind.Run && a.Arg == 909);
        var fin = AchievementTable.All.First(a => a.Kind == AchievementKind.Final && a.Arg == 909);
        Assert.Equal(2, AchievementTable.OwnCount(run, maps, runs, "Me"));
        Assert.Equal(1, AchievementTable.OwnCount(fin, maps, runs, "Me"));
    }
}

public class SpotIndexTests
{
    private static readonly SpotIndex Index = new([
        new DigSpot(13, 612, 100, 100), new DigSpot(16, 612, 101, 100), // shared spot: two grades
        new DigSpot(13, 612, 300, 300),
        new DigSpot(24, 956, 0, 0),
    ]);

    [Fact]
    public void SharedSpotGivesBothCandidatesNearestFirst()
    {
        var c = Index.Candidates(612, 100.2f, 100, 5);
        Assert.Equal([13u, 16u], c.Select(x => x.Rank));
    }

    [Fact]
    public void LoneSpotGivesOneCandidate() => Assert.Equal([13u], Index.Candidates(612, 299, 301).Select(x => x.Rank));

    [Fact]
    public void OtherZoneOrFarAwayGivesNone()
    {
        Assert.Empty(Index.Candidates(612, 0, 0));
        Assert.Empty(Index.Candidates(999, 100, 100));
        Assert.Empty(Index.Candidates(612, float.NaN, 100));
    }

    [Fact]
    public void SharedSpotsCountsBothSides() => Assert.Equal(2, Index.SharedSpots());
}

public class ExportTests
{
    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("a,b", "\"a,b\"")]
    [InlineData("say \"hi\"", "\"say \"\"hi\"\"\"")]
    [InlineData("line\nbreak", "\"line\nbreak\"")]
    [InlineData("=SUM(A1)", "'=SUM(A1)")]
    [InlineData("+1", "'+1")]
    [InlineData("@x,y", "\"'@x,y\"")]
    [InlineData("", "")]
    public void FieldQuotingAndFormulaGuard(string input, string expected) => Assert.Equal(expected, Export.Field(input));

    private static (List<SessionEntry>, List<MapEntry>, List<RunEntry>) Sample()
    {
        var t = new DateTimeOffset(2026, 12, 16, 15, 30, 0, TimeSpan.Zero);
        var sessions = new List<SessionEntry> { new(1, t, t.AddHours(2), "Night, one"), new(2, t.AddDays(1), null, "") };
        var maps = new List<MapEntry>
        {
            new(1, 1, t, "Me", false, MapRanks.Thief, false, 400, true, true, true),
            new(2, 1, t, null, false, 24, true, 956, false, true, false, "=note"),
        };
        var runs = new List<RunEntry> { new(1, 1, 1, 276, t, t.AddMinutes(20), 7, false, 25000) };
        return (sessions, maps, runs);
    }

    [Fact]
    public void SessionsCsvHasOneRowPerSessionAndInvariantNumbers()
    {
        var (s, m, r) = Sample();
        var csv = Export.SessionsCsv(s, m, r);
        var lines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, lines.Length);
        Assert.StartsWith("Session,Label,Start,End,Maps used,Portals,Portal rate", lines[0]);
        Assert.Equal("1,\"Night, one\",2026-12-16T15:30:00Z,2026-12-16T17:30:00Z,2,1,50.0,1,1,100.0,1,1,1,100.0,1,1,100.0,25000", lines[1]);
        Assert.StartsWith("2,,2026-12-17T15:30:00Z,,0,0,,0,0,", lines[2]);
    }

    [Fact]
    public void MapsCsvUsesTheRankNamesItIsGiven()
    {
        var (_, m, _) = Sample();
        var csv = Export.MapsCsv(m, r => r == MapRanks.Thief ? "Timeworn Thief's Map" : $"rank {r}");
        Assert.Contains(",14,Timeworn Thief's Map,no,400,yes,yes,yes,yes,", csv);
        Assert.Contains(",24,rank 24,yes,956,no,yes,no,no,'=note", csv);
    }

    [Fact]
    public void MapsCsvAppendsDutyCandidatesFlagsAndPosition()
    {
        var t = new DateTimeOffset(2026, 12, 21, 14, 35, 0, TimeSpan.Zero);
        var maps = new[]
        {
            new MapEntry(1, 1, t, "Me@W", false, 24, true, 1189, true, true, true, null, 909, "24,26", 123.5f, -45.25f),
            new MapEntry(2, 1, t, null, false, null, false, 1189, false, true, false, Deleted: true, Manual: true),
        };
        var lines = Export.MapsCsv(maps, r => $"rank {r}").Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("Id,Session,Time,Owner,Owner inferred,Rank id,Map,Map inferred,Territory,Deciphered,Used,Portal,Thief,Note," +
            "Duty id,Grade candidates,Manual,Deleted,X,Z", lines[0]);
        Assert.Equal("1,1,2026-12-21T14:35:00Z,Me@W,no,24,rank 24,yes,1189,yes,yes,yes,no,,909,24 26,no,no,123.5,-45.25", lines[1]);
        Assert.Equal("2,1,2026-12-21T14:35:00Z,,no,,,no,1189,no,yes,no,no,,,,yes,yes,,", lines[2]);
    }

    [Fact]
    public void RunsCsvMarksFinalRooms()
    {
        var (_, _, r) = Sample();
        var csv = Export.RunsCsv(r);
        Assert.Contains("1,1,1,276,The Hidden Canals of Uznair,2026-12-16T15:30:00Z,2026-12-16T15:50:00Z,7,7,yes,no,25000", csv);
    }

    [Fact]
    public void RunsCsvAppendsClearedFailedOwner()
    {
        var t = new DateTimeOffset(2026, 12, 21, 14, 38, 0, TimeSpan.Zero);
        var runs = new[]
        {
            new RunEntry(1, 1, 1, 909, t, t.AddMinutes(17), 4, false, 0, Failed: true, Owner: "Me@W"),
            new RunEntry(2, 2, 1, 909, t.AddMinutes(37), null, 5, false, 0, Cleared: true),
        };
        var lines = Export.RunsCsv(runs).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.EndsWith(",Wiped,Gil,Cleared,Failed,Owner", lines[0]);
        Assert.Equal("1,1,1,909,The Shifting Gymnasion Agonon,2026-12-21T14:38:00Z,2026-12-21T14:55:00Z,4,5,no,no,0,no,yes,Me@W", lines[1]);
        Assert.Equal("2,2,1,909,The Shifting Gymnasion Agonon,2026-12-21T15:15:00Z,,5,5,yes,no,0,yes,no,", lines[2]);
    }

    [Fact]
    public void LootCsvHasOneRowPerLine()
    {
        var t = new DateTimeOffset(2026, 12, 21, 15, 0, 0, TimeSpan.Zero);
        var loot = new[]
        {
            new LootEntry(1, 1, 2, 2, t, 1, false, 80_000, "Me@W", true),
            new LootEntry(2, 1, 2, 2, t, 37002, true, 1, null, false, Dropped: true),
        };
        var lines = Export.LootCsv(loot, id => id == 1 ? "Gil" : "Gem, cut").Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("Id,Session,Map,Run,Time,Item id,Item,HQ,Quantity,Recipient,Mine,Dropped", lines[0]);
        Assert.Equal("1,1,2,2,2026-12-21T15:00:00Z,1,Gil,no,80000,Me@W,yes,no", lines[1]);
        Assert.Equal("2,1,2,2,2026-12-21T15:00:00Z,37002,\"Gem, cut\",yes,1,,no,yes", lines[2]);
        Assert.Single(Export.LootCsv([], _ => "").Split("\r\n", StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public void CheckpointsCsvWritesKindAndTierNames()
    {
        var t = new DateTimeOffset(2026, 12, 21, 14, 40, 0, TimeSpan.Zero);
        var cps = new[]
        {
            new CheckpointEntry(1, 1, t, 1, CheckpointKind.Summon, SummonTier.Failed, 12345, true),
            new CheckpointEntry(2, 1, t.AddMinutes(15), 4, CheckpointKind.Failed),
        };
        var lines = Export.CheckpointsCsv(cps).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("Id,Run,Time,Stage,Kind,Tier,BNpcName,Saved", lines[0]);
        Assert.Equal("1,1,2026-12-21T14:40:00Z,1,Summon,Failed,12345,yes", lines[1]);
        Assert.Equal("2,1,2026-12-21T14:55:00Z,4,Failed,None,,no", lines[2]);
    }

    [Fact]
    public void MembersCsvWritesSeenTimes()
    {
        var t = new DateTimeOffset(2026, 12, 21, 14, 30, 0, TimeSpan.Zero);
        var lines = Export.MembersCsv([new MemberEntry(1, "MemberA@W", t, t.AddHours(3))]).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(["Session,Player,First seen,Last seen", "1,MemberA@W,2026-12-21T14:30:00Z,2026-12-21T17:30:00Z"], lines);
    }

    [Fact]
    public void JsonVersion2CarriesEverything()
    {
        var t = new DateTimeOffset(2026, 12, 21, 14, 30, 0, TimeSpan.Zero);
        var d = new HistoryData(
            [new SessionEntry(1, t, t.AddHours(3), "Night", "Me@W")],
            [new MapEntry(1, 1, t, "Me@W", false, 24, false, 1189, true, true, true, DutyCfc: 909),
             new MapEntry(2, 1, t, "MemberA@W", true, 24, true, 1189, false, true, true, DutyCfc: 909)],
            [new RunEntry(1, 1, 1, 909, t, t.AddMinutes(17), 4, false, 0, Failed: true),
             new RunEntry(2, 2, 1, 909, t.AddMinutes(40), t.AddMinutes(65), 5, false, 0, Cleared: true)],
            [new CheckpointEntry(1, 2, t.AddMinutes(65), 5, CheckpointKind.Completed)],
            [new LootEntry(1, 1, 1, 1, t, 1, false, 60_000, "Me@W", true), new LootEntry(2, 1, 2, 2, t, 1, false, 88_960, "Me@W", true),
             new LootEntry(3, 1, 2, 2, t, 28, false, 184, "Me@W", true)],
            [new MemberEntry(1, "Me@W", t, t.AddHours(3)), new MemberEntry(1, "MemberA@W", t, t.AddHours(3))]);
        using var doc = JsonDocument.Parse(Export.Json(d, DateTimeOffset.UnixEpoch));
        var root = doc.RootElement;
        Assert.Equal("MapParty14-history", root.GetProperty("format").GetString());
        Assert.Equal(2, root.GetProperty("version").GetInt32());
        Assert.Equal(1, root.GetProperty("sessions").GetArrayLength());
        var summary = root.GetProperty("sessions")[0].GetProperty("summary");
        Assert.Equal(148_960, summary.GetProperty("Gil").GetInt64()); // gil from the loot rows
        Assert.Equal(1, summary.GetProperty("All").GetProperty("Clears").GetInt32());
        Assert.Equal(2, root.GetProperty("maps").GetArrayLength());
        Assert.Equal(2, root.GetProperty("runs").GetArrayLength());
        Assert.Equal("Completed", root.GetProperty("checkpoints")[0].GetProperty("Kind").GetString());
        Assert.Equal(3, root.GetProperty("loot").GetArrayLength());
        Assert.Equal(2, root.GetProperty("members").GetArrayLength());
        Assert.Equal(148_960, root.GetProperty("allTime").GetProperty("Gil").GetInt64());
    }

    [Fact]
    public void JsonVersion2OfAnEmptyHistory()
    {
        using var doc = JsonDocument.Parse(Export.Json(HistoryData.Empty, DateTimeOffset.UnixEpoch));
        Assert.Equal(0, doc.RootElement.GetProperty("loot").GetArrayLength());
        Assert.Equal(0, doc.RootElement.GetProperty("sessions").GetArrayLength());
    }

    [Fact]
    public void JsonRoundTripsTheCounts()
    {
        var (s, m, r) = Sample();
        using var doc = JsonDocument.Parse(Export.Json(s, m, r, DateTimeOffset.UnixEpoch));
        var root = doc.RootElement;
        Assert.Equal("MapParty14-history", root.GetProperty("format").GetString());
        Assert.Equal(1, root.GetProperty("version").GetInt32());
        Assert.Equal(2, root.GetProperty("sessions").GetArrayLength());
        Assert.Equal(2, root.GetProperty("maps").GetArrayLength());
        var thief = root.GetProperty("allTime").GetProperty("Thief");
        Assert.Equal(1, thief.GetProperty("Used").GetInt32());
        Assert.Equal(1, thief.GetProperty("FinalRooms").GetInt32());
    }
}

public class ProbeLogTests
{
    [Fact]
    public void LineCarriesKindTimeAndFields()
    {
        var line = ProbeLog.Line("log", new DateTimeOffset(2026, 12, 16, 0, 0, 0, TimeSpan.Zero), 1123, 909,
            new Dictionary<string, object?> { ["id"] = 3766u, ["params"] = new List<object?> { "Timeworn Map", 2u }, ["kind"] = "ignored" });
        using var doc = JsonDocument.Parse(line);
        var r = doc.RootElement;
        Assert.Equal("log", r.GetProperty("kind").GetString()); // a field may not overwrite the kind
        Assert.Equal(1123u, r.GetProperty("territory").GetUInt32());
        Assert.Equal(909u, r.GetProperty("cfc").GetUInt32());
        Assert.Equal(3766u, r.GetProperty("id").GetUInt32());
        Assert.Equal("Timeworn Map", r.GetProperty("params")[0].GetString());
        Assert.DoesNotContain('\n', line);
    }

    [Fact]
    public void RecordsOnlyWhileStartedAndFlushesOnStop()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mp14-probe-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var log = new ProbeLog();
            log.Add("x", "{}"); // not started: dropped
            log.Start(dir, DateTimeOffset.UtcNow);
            for (var i = 0; i < ProbeLog.RecentMax + 5; i++) log.Add("log", $"{{\"n\":{i}}}");
            Assert.Equal(ProbeLog.RecentMax, log.Recent.Count);
            Assert.Equal(ProbeLog.RecentMax + 5, log.Counts["log"]);
            var path = log.FilePath!;
            log.Stop();
            Assert.False(log.Recording);
            Assert.Equal(ProbeLog.RecentMax + 5, File.ReadAllLines(path).Length);
            log.Add("log", "{}"); // stopped: dropped
            Assert.Equal(ProbeLog.RecentMax + 5, log.Written);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
