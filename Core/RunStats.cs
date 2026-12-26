using System.Globalization;

namespace MapParty14.Core;

/// <summary>A count out of a sample. No value when the sample is empty, so 0 of 0 never shows as 0 %.</summary>
public readonly record struct Rate(int Hits, int Of)
{
    public double? Value => Of == 0 ? null : (double)Hits / Of;

    /// <summary>"48 % (99/205)", or "–" for an empty sample. Rounded to whole percent.</summary>
    public string Text => Of == 0
        ? "–"
        : string.Create(CultureInfo.InvariantCulture, $"{Math.Round(Value!.Value * 100, MidpointRounding.AwayFromZero):0} % ({Hits}/{Of})");
}

/// <summary>The counts for one group of maps (all maps, or Thief's Maps only).</summary>
public sealed record MapGroupStats(
    int Deciphered,
    int Used,
    int Portals,
    Rate PortalRate,
    int Runs,
    int FinalRooms,
    Rate FinalRate,
    int Clears = 0,
    Rate ClearRate = default);

/// <summary>A run card: every map, and Thief's Maps on their own.</summary>
public sealed record RunSummary(MapGroupStats All, MapGroupStats Thief, long Gil);

public static class RunStats
{
    /// <summary>
    /// Portal rate = portals out of maps used. Final rate = runs that reached the final stage out of runs entered;
    /// clear rate = runs that beat it. Thief's Maps count their own runs: the runs whose map is a Thief's Map. A run
    /// with no known map counts in All only. Deleted maps are left out. Gil is your gil from the loot rows (coffers
    /// and dungeons) when <paramref name="loot"/> is given, else the runs' gil.
    /// </summary>
    public static RunSummary Summarise(IEnumerable<MapEntry> maps, IEnumerable<RunEntry> runs, IEnumerable<LootEntry>? loot = null)
    {
        var mapList = maps.Where(m => !m.Deleted).ToList();
        var runList = runs.ToList();
        var thiefIds = mapList.Where(m => m.IsThief).Select(m => m.Id).ToHashSet();
        var all = Group(mapList, runList);
        var thief = Group(mapList.Where(m => m.IsThief), runList.Where(r => r.MapId is { } id && thiefIds.Contains(id)));
        var gil = loot is null ? runList.Sum(r => r.Gil) : loot.Where(l => l.Mine && l.ItemId == 1 && !l.Dropped).Sum(l => (long)l.Quantity);
        return new RunSummary(all, thief, gil);
    }

    private static MapGroupStats Group(IEnumerable<MapEntry> maps, IEnumerable<RunEntry> runs)
    {
        var m = maps.ToList();
        var r = runs.ToList();
        var used = m.Count(x => x.Used);
        var portals = m.Count(x => x.Used && x.Portal);
        var finals = r.Count(x => x.ReachedFinal);
        var clears = r.Count(x => x.Cleared);
        return new MapGroupStats(
            m.Count(x => x.Deciphered),
            used,
            portals,
            new Rate(portals, used),
            r.Count,
            finals,
            new Rate(finals, r.Count),
            clears,
            new Rate(clears, r.Count));
    }
}
