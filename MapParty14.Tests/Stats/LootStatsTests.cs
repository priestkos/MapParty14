using MapParty14.Core;
using Xunit;

namespace MapParty14.Tests;

/// <summary>
/// The 2026-12-21 night (names anonymised): 3 maps, 2 portals to The Shifting Gymnasion Agonon (CFC 909), run 1
/// reached stage 4 and failed, run 2 cleared stage 5; your gil 148,960; 4 "added to the loot list" rows; 184 poetics.
/// </summary>
internal static class LootNight
{
    public const string Me = "Me@W";
    public const string A = "MemberA@W";
    public const string B = "MemberB@W";
    public static readonly DateTimeOffset T0 = new(2026, 12, 21, 14, 30, 0, TimeSpan.Zero);

    public static readonly SessionEntry Session = new(1, T0, T0.AddHours(3).AddMinutes(10), "Monday maps", Me);

    public static readonly List<MapEntry> Maps =
    [
        new(1, 1, T0.AddMinutes(5), Me, false, 24, false, 1189, true, true, true, DutyCfc: 909),
        new(2, 1, T0.AddMinutes(40), A, true, 24, true, 1189, false, true, true, DutyCfc: 909, RankCandidates: "24,26"),
        new(3, 1, T0.AddMinutes(90), B, false, 24, false, 1189, false, true, false),
    ];

    public static readonly List<RunEntry> Runs =
    [
        new(1, 1, 1, 909, T0.AddMinutes(8), T0.AddMinutes(25), 4, false, 0, Failed: true, Owner: Me),
        new(2, 2, 1, 909, T0.AddMinutes(45), T0.AddMinutes(70), 5, false, 0, Cleared: true, Owner: A),
    ];

    public static readonly List<LootEntry> Loot =
    [
        new(1, 1, 1, null, T0.AddMinutes(6), 1, false, 8_960, Me, true),        // coffer gil
        new(2, 1, 1, 1, T0.AddMinutes(20), 1, false, 60_000, Me, true),
        new(3, 1, 2, 2, T0.AddMinutes(60), 1, false, 80_000, Me, true),
        new(4, 1, 2, 2, T0.AddMinutes(61), 37000, false, 1, null, false, Dropped: true),
        new(5, 1, 2, 2, T0.AddMinutes(61), 37000, false, 1, null, false, Dropped: true),
        new(6, 1, 2, 2, T0.AddMinutes(61), 37001, false, 2, null, false, Dropped: true),
        new(7, 1, 2, 2, T0.AddMinutes(61), 37002, true, 1, null, false, Dropped: true),
        new(8, 1, 2, 2, T0.AddMinutes(62), 37000, false, 1, A, false),
        new(9, 1, 2, 2, T0.AddMinutes(62), 37000, false, 1, Me, true),
        new(10, 1, 2, 2, T0.AddMinutes(63), 37001, false, 2, B, false),
        new(11, 1, 2, 2, T0.AddMinutes(63), 37002, true, 1, Me, true),
        new(12, 1, 2, 2, T0.AddMinutes(70), 28, false, 184, Me, true),       // poetics
    ];

    public static readonly List<CheckpointEntry> Checkpoints =
    [
        new(1, 1, T0.AddMinutes(10), 1, CheckpointKind.Summon, SummonTier.Lesser, 12345),
        new(2, 1, T0.AddMinutes(25), 4, CheckpointKind.Failed),
        new(3, 2, T0.AddMinutes(70), 5, CheckpointKind.Completed),
    ];

    public static readonly List<MemberEntry> Members =
    [
        new(1, Me, T0, T0.AddHours(3)),
        new(1, A, T0, T0.AddHours(3)),
        new(1, B, T0.AddMinutes(30), T0.AddHours(2)),
    ];

    public static HistoryData Data => new([Session], Maps, Runs, Checkpoints, Loot, Members);

    public static long? Price(uint item, bool hq) => (item, hq) switch
    {
        (37000, false) => 12_000,
        (37001, false) => 3_500,
        _ => null,
    };
}

public class LootStatsTests
{
    [Fact]
    public void GroupsByItemAndQualityAndLeavesGilOut()
    {
        var rows = LootStats.Summarise(LootNight.Loot);
        Assert.DoesNotContain(rows, r => r.ItemId == 1);
        Assert.Equal(4, rows.Count);
        Assert.Equal(new LootRow(28, false, 0, 184, 184, null), rows[0]);        // most obtained first
        Assert.Equal(new LootRow(37000, false, 2, 2, 1, null), rows[1]);
        Assert.Equal(new LootRow(37001, false, 2, 2, 0, null), rows[2]);
        Assert.Equal(new LootRow(37002, true, 1, 1, 1, null), rows[3]);
    }

    [Fact]
    public void DroppedCountsQuantitiesOfLootListRowsOnly()
    {
        var rows = LootStats.Summarise(LootNight.Loot);
        Assert.Equal(5, rows.Sum(r => r.Dropped)); // 4 rows: 1 + 1 + 2 + 1
    }

    [Fact]
    public void HqAndNqAreSeparateRows()
    {
        var t = LootNight.T0;
        var rows = LootStats.Summarise([
            new(1, 1, null, null, t, 500, false, 3, LootNight.Me, true),
            new(2, 1, null, null, t, 500, true, 1, LootNight.A, false),
        ]);
        Assert.Equal([(500u, false), (500u, true)], rows.Select(r => (r.ItemId, r.Hq)));
        Assert.Equal(3, rows[0].Obtained);
        Assert.Equal(0, rows[1].ObtainedByMe);
    }

    [Fact]
    public void MineOnlyCountsYourObtainedButKeepsDrops()
    {
        var rows = LootStats.Summarise(LootNight.Loot, mineOnly: true);
        var x = rows.Single(r => r.ItemId == 37000);
        Assert.Equal(2, x.Dropped);
        Assert.Equal(1, x.Obtained);
        Assert.Equal(0, rows.Single(r => r.ItemId == 37001).Obtained);
    }

    [Fact]
    public void PriceFillsUnitPriceAndValue()
    {
        var rows = LootStats.Summarise(LootNight.Loot, LootNight.Price);
        var x = rows.Single(r => r.ItemId == 37000);
        Assert.Equal(12_000, x.UnitPrice);
        Assert.Equal(24_000, x.Value);
        Assert.Null(rows.Single(r => r.ItemId == 28).Value);
    }

    [Fact]
    public void TiesAreOrderedByItemId()
    {
        var t = LootNight.T0;
        var rows = LootStats.Summarise([
            new(1, 1, null, null, t, 900, false, 1, null, false),
            new(2, 1, null, null, t, 700, false, 1, null, false),
        ]);
        Assert.Equal([700u, 900u], rows.Select(r => r.ItemId));
    }

    [Fact]
    public void EmptyLootGivesNoRowsAndHeaderOnlyCsv()
    {
        Assert.Empty(LootStats.Summarise([]));
        Assert.Equal("Category,Quality,Name,Dropped,Obtained,Unit Price\r\n", LootStats.Csv([], _ => "", _ => ""));
    }

    [Fact]
    public void CsvHasMpaColumnsQualityAndBlankUnknownPrice()
    {
        var rows = LootStats.Summarise(LootNight.Loot, LootNight.Price);
        var csv = LootStats.Csv(rows, id => id == 28 ? "Currency" : "Materia", id => id switch
        {
            28 => "Allagan Tomestone of Poetics",
            37000 => "Gem, \"cut\"",
            _ => $"Item {id}",
        });
        var lines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("Category,Quality,Name,Dropped,Obtained,Unit Price", lines[0]);
        Assert.Equal("Currency,NQ,Allagan Tomestone of Poetics,0,184,", lines[1]);
        Assert.Equal("Materia,NQ,\"Gem, \"\"cut\"\"\",2,2,12000", lines[2]);
        Assert.Equal("Materia,HQ,Item 37002,1,1,", lines[4]);
        Assert.Equal(5, lines.Length);
    }
}
