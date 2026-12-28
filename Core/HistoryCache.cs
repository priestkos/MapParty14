namespace MapParty14.Core;

internal sealed class HistorySnapshot
{
    internal const int PageSize = 50;
    private readonly HistoryData data;
    private readonly (SessionEntry Session, RunSummary Summary)[] rows;
    internal int SessionCount => rows.Length;
    internal int MapCount => data.Maps.Count;
    internal int RunCount => data.Runs.Count;
    internal RunSummary AllTime { get; }
    internal RunSummary? Current { get; }
    private readonly Dictionary<AchievementDef, int> achievementCounts = [];
    private string? player;

    internal int OwnCount(AchievementDef def, string? me)
    {
        if (player != me)
        {
            achievementCounts.Clear();
            player = me;
        }
        if (!achievementCounts.TryGetValue(def, out var count))
            achievementCounts[def] = count = AchievementTable.OwnCount(def, data.Maps, data.Runs, me);
        return count;
    }

    internal HistorySnapshot(HistoryData data)
    {
        this.data = data;
        AllTime = RunStats.Summarise(data.Maps, data.Runs, data.Loot);
        var maps = data.Maps.ToLookup(m => m.SessionId);
        var runs = data.Runs.ToLookup(r => r.SessionId);
        var loot = data.Loot.ToLookup(l => l.SessionId);
        rows = new (SessionEntry, RunSummary)[data.Sessions.Count];
        for (int i = 0; i < rows.Length; i++)
        {
            var s = data.Sessions[^(i + 1)];
            var summary = RunStats.Summarise(maps[s.Id], runs[s.Id], loot[s.Id]);
            rows[i] = (s, summary);
            if (s.End is null && Current is null) Current = summary;
        }
    }

    // CSV uses run gil, not the loot gil displayed on the cards.
    internal string SessionsCsv() => Export.SessionsCsv(data.Sessions, data.Maps, data.Runs);

    internal static int PageCount(int count) => (count - 1) / PageSize + 1;

    internal ReadOnlySpan<(SessionEntry Session, RunSummary Summary)> Page(int page)
    {
        var start = Math.Clamp(page, 0, PageCount(rows.Length) - 1) * PageSize;
        return rows.AsSpan(start, Math.Min(PageSize, rows.Length - start));
    }
}

internal sealed class StatsSnapshot(HistoryData all, StatsFilter filter)
{
    private MapEntry[]? maps;
    private RunEntry[]? runs;
    internal IReadOnlyList<MapEntry> AllMaps { get; } = all.Maps;
    internal HistoryData Data { get; } = filter.Apply(all);
    internal IReadOnlyList<MapEntry> Maps => maps ??= Data.Maps.OrderByDescending(m => m.Time).ToArray();
    internal IReadOnlyList<RunEntry> Runs => runs ??= Data.Runs.OrderByDescending(r => r.Start).ToArray();
}

// Single entry per view, owned by the draw thread. Publish only after a successful load.
internal sealed class SnapshotCache<TKey, T>(long lifetimeMs, Func<T> load) where T : class
{
    private T? snapshot;
    private TKey? key;
    private long loadedAt;

    internal T Get(TKey requested, long now)
    {
        if (snapshot is not null && now - loadedAt < lifetimeMs && EqualityComparer<TKey>.Default.Equals(requested, key))
            return snapshot;
        snapshot = load();
        key = requested;
        loadedAt = now;
        return snapshot;
    }
}
