using System.Diagnostics;
using MapParty14.Core;
using Xunit;
using Xunit.Abstractions;

namespace MapParty14.Tests;

public class HistoryCacheTests(ITestOutputHelper output)
{
    private static HistoryData Sample(int n)
    {
        var start = DateTimeOffset.UnixEpoch;
        var ids = Enumerable.Range(1, n);
        return new HistoryData(
            ids.Select(i => new SessionEntry(i, start.AddDays(i), i == n ? null : start.AddDays(i + 1), $"night,{i}")).ToList(),
            ids.Select(i => new MapEntry(i, i, start.AddDays(i / 2), "Player", false, i % 2 == 0 ? MapRanks.Thief : null,
                false, 1, true, true, i % 3 == 0)).ToList(),
            ids.Select(i => new RunEntry(i, i % 3 == 0 ? null : i, i, TreasureDuties.All[0].ContentFinderConditionId,
                start.AddDays(i / 2), null, 7, false, 999, i % 2 == 0)).ToList(), [],
            ids.Select(i => new LootEntry(i, i, i, null, start, 1, false, i, null, true, i % 3 == 0)).ToList(), []);
    }

    private static RunSummary Legacy(HistoryData d, SessionEntry s) => RunStats.Summarise(
        d.Maps.Where(m => m.SessionId == s.Id), d.Runs.Where(r => r.SessionId == s.Id), d.Loot.Where(l => l.SessionId == s.Id));

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(50)]
    [InlineData(51)]
    [InlineData(100)]
    [InlineData(101)]
    public void PagesAndCardsMatchFullHistory(int n)
    {
        var d = Sample(n);
        var snapshot = new HistorySnapshot(d);
        Assert.Equal(RunStats.Summarise(d.Maps, d.Runs, d.Loot), snapshot.AllTime);
        Assert.Equal(n == 0 ? null : Legacy(d, d.Sessions[^1]), snapshot.Current);
        Assert.Equal(Export.SessionsCsv(d.Sessions, d.Maps, d.Runs), snapshot.SessionsCsv());
        var pages = Math.Max(1, (n + 49) / 50);
        Assert.Equal(pages, HistorySnapshot.PageCount(n));
        for (var page = 0; page < pages; page++)
        {
            var rows = snapshot.Page(page);
            Assert.Equal(Math.Min(50, n - page * 50), rows.Length);
            for (int i = 0; i < rows.Length; i++)
            {
                var expected = d.Sessions[n - 1 - page * 50 - i];
                Assert.Equal(expected, rows[i].Session);
                Assert.Equal(Legacy(d, expected), rows[i].Summary);
            }
        }
        if (n > 0) Assert.Equal(1, snapshot.Page(int.MaxValue)[^1].Session.Id);
    }

    [Fact]
    public void AchievementCountsFollowTheSnapshotAndPlayer()
    {
        var data = Sample(6);
        var snapshot = new HistorySnapshot(data);
        var dig = new AchievementDef(1, AchievementKind.Dig, MapRanks.Thief);
        var run = new AchievementDef(2, AchievementKind.Run, data.Runs[0].ContentFinderConditionId);
        foreach (var me in new[] { "Player", "Other", null, "Player" })
            foreach (var def in new[] { dig, run })
                Assert.Equal(AchievementTable.OwnCount(def, data.Maps, data.Runs, me), snapshot.OwnCount(def, me));
        Assert.True(snapshot.OwnCount(dig, "Player") > 0);
        Assert.Equal(0, new HistorySnapshot(HistoryData.Empty).OwnCount(dig, "Player"));
    }

    [Fact]
    public void EditsDeletesAndTimeoutRefreshIndependentSnapshots()
    {
        var d = Sample(51);
        var history = new SnapshotCache<long, HistorySnapshot>(5000, () => new HistorySnapshot(d));
        var deleted = false;
        var stats = new SnapshotCache<(long, bool), StatsSnapshot>(10000,
            () => new StatsSnapshot(d, new StatsFilter { IncludeDeleted = deleted }));
        var before = stats.Get((1, false), 0);
        var old = history.Get(1, 0);
        d = d with { Maps = d.Maps.Skip(1).ToList(), Sessions = [d.Sessions[0] with { End = null }] };
        Assert.Same(old, history.Get(1, 4999));
        Assert.Equal(0, history.Get(2, 4999).Current!.All.Used);
        Assert.Same(before, stats.Get((1, false), 9999));
        Assert.NotSame(before, stats.Get((2, false), 9999));
        d = Sample(1);
        d = d with { Maps = [d.Maps[0] with { Deleted = true }] };
        Assert.Equal(1, history.Get(2, 9999).SessionCount);
        var hidden = stats.Get((2, false), 19999);
        Assert.Empty(hidden.Maps);
        Assert.Single(hidden.AllMaps);
        deleted = true;
        Assert.Single(stats.Get((2, true), 19999).Maps);
    }

    [Fact]
    public void StatsKeepStableTiesAndFullExportsWithoutResorting()
    {
        var d = Sample(123);
        var filter = new StatsFilter { ClearedOnly = true };
        var filtered = filter.Apply(d);
        var snapshot = new StatsSnapshot(d, filter);
        Assert.Same(snapshot.Maps, snapshot.Maps);
        Assert.Same(snapshot.Runs, snapshot.Runs);
        var maps = filtered.Maps.OrderByDescending(m => m.Time).ToList();
        var runs = filtered.Runs.OrderByDescending(r => r.Start).ToList();
        Assert.Equal(Export.MapsCsv(maps, x => x.ToString()), Export.MapsCsv(snapshot.Maps, x => x.ToString()));
        Assert.Equal(Export.RunsCsv(runs), Export.RunsCsv(snapshot.Runs));
        Assert.Equal(filtered.Maps, snapshot.Data.Maps);
        Assert.Equal(filtered.Runs, snapshot.Data.Runs);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(1000)]
    public void RepeatedDrawWork(int n)
    {
        var d = Sample(n);
        var filtered = new StatsFilter().Apply(d);
        var history = new SnapshotCache<long, HistorySnapshot>(5000, () => new HistorySnapshot(d));
        var stats = new SnapshotCache<long, StatsSnapshot>(10000, () => new StatsSnapshot(d, new StatsFilter()));
        long Before()
        {
            var current = d.Sessions.Last(s => s.End is null);
            long value = Legacy(d, current).Gil + RunStats.Summarise(d.Maps, d.Runs, d.Loot).Gil;
            int i = 0;
            foreach (var s in d.Sessions.Reverse())
            {
                var row = Legacy(d, s);
                if (i++ < 50) value += row.Gil;
            }
            return value + filtered.Maps.OrderByDescending(m => m.Time).ToList()[0].Id
                         + filtered.Runs.OrderByDescending(r => r.Start).ToList()[0].Id;
        }
        long After()
        {
            var h = history.Get(1, 0);
            var view = stats.Get(1, 0);
            long value = h.Current!.Gil + h.AllTime.Gil;
            foreach (var row in h.Page(0)) value += row.Summary.Gil;
            return value + view.Maps[0].Id + view.Runs[0].Id;
        }
        long Measure(string name, Func<long> draw, int repeats)
        {
            long result = 0;
            var bytes = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            for (int i = 0; i < repeats; i++) result += draw();
            var elapsed = Stopwatch.GetElapsedTime(start);
            bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
            output.WriteLine($"n={n} {name} x{repeats}: {elapsed.TotalMilliseconds:F4} ms, {bytes} bytes");
            return result;
        }
        Assert.Equal(Measure("legacy", Before, 1), Measure("refresh", After, 1));
        Assert.Equal(Measure("legacy", Before, 10), Measure("cached", After, 10));
    }
}
