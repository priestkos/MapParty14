using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MapParty14.Core;

/// <summary>
/// CSV and JSON exports of the history. CSV is RFC 4180 (comma, CRLF, quotes doubled), invariant culture, times in
/// ISO-8601 UTC, so a spreadsheet in any locale reads the same numbers. Rank and duty names are passed in by the
/// caller (they come from the client's sheets in its language).
/// </summary>
public static class Export
{
    /// <summary>
    /// One row per session with its <see cref="RunStats.Summarise"/> counts (gil from the runs, as in version 1).
    /// Rates are percent with one decimal, blank for an empty sample.
    /// </summary>
    public static string SessionsCsv(IEnumerable<SessionEntry> sessions, IEnumerable<MapEntry> maps, IEnumerable<RunEntry> runs)
    {
        var mapList = maps.ToList();
        var runList = runs.ToList();
        var sb = new StringBuilder();
        Row(sb, "Session", "Label", "Start", "End", "Maps used", "Portals", "Portal rate", "Runs", "Final rooms", "Final rate",
            "Thief used", "Thief deciphered", "Thief portals", "Thief portal rate", "Thief runs", "Thief final rooms", "Thief final rate", "Gil");
        foreach (var s in sessions)
        {
            var sum = RunStats.Summarise(mapList.Where(m => m.SessionId == s.Id), runList.Where(r => r.SessionId == s.Id));
            Row(sb, N(s.Id), s.Label, T(s.Start), s.End is { } e ? T(e) : "",
                N(sum.All.Used), N(sum.All.Portals), R(sum.All.PortalRate), N(sum.All.Runs), N(sum.All.FinalRooms), R(sum.All.FinalRate),
                N(sum.Thief.Used), N(sum.Thief.Deciphered), N(sum.Thief.Portals), R(sum.Thief.PortalRate), N(sum.Thief.Runs),
                N(sum.Thief.FinalRooms), R(sum.Thief.FinalRate), N(sum.Gil));
        }
        return sb.ToString();
    }

    /// <summary>
    /// One row per map, deleted ones included (marked in "Deleted"). "Map" is the grade name from
    /// <paramref name="rankName"/>; "Grade candidates" lists every grade the dig spot fits, space separated; X and Z
    /// are world coordinates of the dig (blank when unknown).
    /// </summary>
    public static string MapsCsv(IEnumerable<MapEntry> maps, Func<uint, string> rankName)
    {
        var sb = new StringBuilder();
        Row(sb, "Id", "Session", "Time", "Owner", "Owner inferred", "Rank id", "Map", "Map inferred", "Territory",
            "Deciphered", "Used", "Portal", "Thief", "Note", "Duty id", "Grade candidates", "Manual", "Deleted", "X", "Z");
        foreach (var m in maps)
            Row(sb, N(m.Id), N(m.SessionId), T(m.Time), m.Owner ?? "", B(m.OwnerInferred), m.Rank is { } r ? N(r) : "",
                m.Rank is { } r2 ? rankName(r2) : "", B(m.RankInferred), N(m.TerritoryId), B(m.Deciphered), B(m.Used),
                B(m.Portal), B(m.IsThief), m.Note ?? "", m.DutyCfc is { } c ? N(c) : "",
                string.Join(" ", m.Candidates.Select(x => N(x))), B(m.Manual), B(m.Deleted), F(m.X), F(m.Z));
        return sb.ToString();
    }

    /// <summary>
    /// One row per run. "Duty" is the English name from <see cref="TreasureDuties"/>; "Final room" means the last stage
    /// was reached, "Cleared" that it was beaten, "Failed" that the run ended early. Owner is the map owner's key.
    /// </summary>
    public static string RunsCsv(IEnumerable<RunEntry> runs)
    {
        var sb = new StringBuilder();
        Row(sb, "Id", "Map", "Session", "Duty id", "Duty", "Start", "End", "Stage reached", "Stages", "Final room", "Wiped", "Gil",
            "Cleared", "Failed", "Owner");
        foreach (var r in runs)
            Row(sb, N(r.Id), r.MapId is { } m ? N(m) : "", N(r.SessionId), N(r.ContentFinderConditionId), r.Duty?.Name ?? "",
                T(r.Start), r.End is { } e ? T(e) : "", N(r.StageReached), r.Duty is { } d ? N(d.Stages) : "",
                B(r.ReachedFinal), B(r.Wiped), N(r.Gil), B(r.Cleared), B(r.Failed), r.Owner ?? "");
        return sb.ToString();
    }

    /// <summary>
    /// One row per loot line, gil (item 1) included. "Item" is the name from <paramref name="itemName"/>; "Dropped"
    /// marks "added to the loot list" lines, the others were obtained by "Recipient" (blank when unknown).
    /// </summary>
    public static string LootCsv(IEnumerable<LootEntry> loot, Func<uint, string> itemName)
    {
        var sb = new StringBuilder();
        Row(sb, "Id", "Session", "Map", "Run", "Time", "Item id", "Item", "HQ", "Quantity", "Recipient", "Mine", "Dropped");
        foreach (var l in loot)
            Row(sb, N(l.Id), N(l.SessionId), l.MapId is { } m ? N(m) : "", l.RunId is { } r ? N(r) : "", T(l.Time),
                N(l.ItemId), itemName(l.ItemId), B(l.Hq), N(l.Quantity), l.Recipient ?? "", B(l.Mine), B(l.Dropped));
        return sb.ToString();
    }

    /// <summary>
    /// One row per run checkpoint. Kind and Tier are the enum names (<see cref="CheckpointKind"/>,
    /// <see cref="SummonTier"/>); "BNpcName" is the summon's BNpcName row id (blank when 0); "Saved" marks a failed
    /// invocation that something drove off.
    /// </summary>
    public static string CheckpointsCsv(IEnumerable<CheckpointEntry> checkpoints)
    {
        var sb = new StringBuilder();
        Row(sb, "Id", "Run", "Time", "Stage", "Kind", "Tier", "BNpcName", "Saved");
        foreach (var c in checkpoints)
            Row(sb, N(c.Id), N(c.RunId), T(c.Time), N(c.Stage), c.Kind.ToString(), c.Tier.ToString(),
                c.BNpcName == 0 ? "" : N(c.BNpcName), B(c.Saved));
        return sb.ToString();
    }

    /// <summary>One row per party member per session, with the first and last time they were seen in the party.</summary>
    public static string MembersCsv(IEnumerable<MemberEntry> members)
    {
        var sb = new StringBuilder();
        Row(sb, "Session", "Player", "First seen", "Last seen");
        foreach (var m in members)
            Row(sb, N(m.SessionId), m.Player, T(m.FirstSeen), T(m.LastSeen));
        return sb.ToString();
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>
    /// Version 1 of the JSON export (sessions, maps and runs only, gil from the runs). Kept for callers and tests that
    /// still use it; <see cref="Json(HistoryData, DateTimeOffset)"/> is the full export.
    /// </summary>
    public static string Json(IEnumerable<SessionEntry> sessions, IEnumerable<MapEntry> maps, IEnumerable<RunEntry> runs, DateTimeOffset exportedAt)
    {
        var mapList = maps.ToList();
        var runList = runs.ToList();
        var doc = new
        {
            format = "MapParty14-history",
            version = 1,
            exportedAt = exportedAt.UtcDateTime,
            allTime = RunStats.Summarise(mapList, runList),
            sessions = sessions.Select(s => new
            {
                session = s,
                summary = RunStats.Summarise(mapList.Where(m => m.SessionId == s.Id), runList.Where(r => r.SessionId == s.Id)),
            }),
            maps = mapList,
            runs = runList,
        };
        return JsonSerializer.Serialize(doc, JsonOptions);
    }

    /// <summary>
    /// The whole history as one JSON document, format "MapParty14-history" version 2: an all-time summary, each
    /// session with its <see cref="RunStats.Summarise"/> summary (gil from that session's loot rows), then every map
    /// (deleted ones included), run, checkpoint, loot line and member row. Enums are written as names, times in UTC.
    /// </summary>
    public static string Json(HistoryData d, DateTimeOffset exportedAt)
    {
        var doc = new
        {
            format = "MapParty14-history",
            version = 2,
            exportedAt = exportedAt.UtcDateTime,
            allTime = RunStats.Summarise(d.Maps, d.Runs, d.Loot),
            sessions = d.Sessions.Select(s => new
            {
                session = s,
                summary = RunStats.Summarise(d.Maps.Where(m => m.SessionId == s.Id), d.Runs.Where(r => r.SessionId == s.Id),
                    d.Loot.Where(l => l.SessionId == s.Id)),
            }),
            maps = d.Maps,
            runs = d.Runs,
            checkpoints = d.Checkpoints,
            loot = d.Loot,
            members = d.Members,
        };
        return JsonSerializer.Serialize(doc, JsonOptions);
    }

    // ---- CSV helpers ----

    private static string N(long v) => v.ToString(CultureInfo.InvariantCulture);
    private static string B(bool v) => v ? "yes" : "no";
    private static string T(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
    private static string F(float? v) => v is { } f ? f.ToString("0.###", CultureInfo.InvariantCulture) : "";
    private static string R(Rate r) => r.Value is { } v ? (v * 100).ToString("0.0", CultureInfo.InvariantCulture) : "";

    /// <summary>
    /// One CSV field. Quoted when it holds a comma, quote, CR or LF; quotes inside are doubled. A field starting with
    /// = + @ or a tab gets a leading apostrophe so a spreadsheet does not run a typed note as a formula.
    /// </summary>
    public static string Field(string s)
    {
        if (s.Length > 0 && s[0] is '=' or '+' or '@' or '\t') s = "'" + s;
        return s.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }

    /// <summary>Appends one CSV line: every field through <see cref="Field"/>, joined by commas, ended by CRLF.</summary>
    internal static void Row(StringBuilder sb, params string[] fields)
    {
        sb.Append(string.Join(",", fields.Select(Field)));
        sb.Append("\r\n");
    }
}
