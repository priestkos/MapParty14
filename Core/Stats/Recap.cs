using System.Globalization;
using System.Text;

namespace MapParty14.Core;

/// <summary>
/// A one-session recap for the clipboard (N6): the user pastes it where they like; the plugin never sends it to chat.
/// Counts come from <see cref="RunStats.Summarise"/> over the session's live (not deleted) maps, its runs and its loot,
/// so the gil is your own gil from the loot rows. "Maps" are the maps used (dug) that night, grouped by owner and by
/// grade; deciphered maps not yet dug are left out (chosen here). Rates use <see cref="Rate.Text"/> ("50 % (1/2)").
/// Times are shown in the offset the session was stored with. MPA has no recap; the layout is chosen here.
/// </summary>
public static class Recap
{
    /// <summary>
    /// Plain text, one fact per line (Discord shows it as written): title line with label and time span, maps used
    /// with per-owner and per-grade counts, portals with the portal rate, one line per duty with each run's stage
    /// reached and how it ended, overall final-room and clear rates, and your gil.
    /// </summary>
    public static string Plain(SessionEntry s, HistoryData d, Func<uint, string> rankName, Func<uint, string> dutyName, Func<string, string> playerLabel)
    {
        var c = Collect(s, d);
        var sb = new StringBuilder();
        sb.Append("MapParty14 recap: ").Append(Title(s)).Append('\n');
        sb.Append("Maps: ").Append(N(c.Used.Count));
        if (c.Used.Count > 0)
            sb.Append(" (").Append(Owners(c.Used, playerLabel)).Append("; ").Append(Grades(c.Used, rankName)).Append(')');
        sb.Append('\n');
        sb.Append("Portals: ").Append(N(c.Sum.All.Portals)).Append(", rate ").Append(c.Sum.All.PortalRate.Text).Append('\n');
        sb.Append("Runs: ").Append(N(c.Runs.Count)).Append('\n');
        foreach (var g in Duties(c.Runs))
        {
            var runs = g.ToList();
            sb.Append("- ").Append(dutyName(g.Key)).Append(": ")
                .Append(string.Join(", ", runs.Select(r => $"stage {StageText(r)} {Outcome(r)}")))
                .Append("; final ").Append(new Rate(runs.Count(r => r.ReachedFinal), runs.Count).Text)
                .Append(", clear ").Append(new Rate(runs.Count(r => r.Cleared), runs.Count).Text)
                .Append('\n');
        }
        sb.Append("Final room: ").Append(c.Sum.All.FinalRate.Text).Append('\n');
        sb.Append("Cleared: ").Append(c.Sum.All.ClearRate.Text).Append('\n');
        sb.Append("Your gil: ").Append(N(c.Sum.Gil)).Append('\n');
        return sb.ToString();
    }

    /// <summary>
    /// The same facts as Markdown: a heading, a two-column table (maps, portals, runs, final room, cleared, your gil),
    /// then a per-duty table (runs, stages reached with outcome, final rate, clear rate) when there were runs.
    /// Pipes in names are escaped.
    /// </summary>
    public static string Markdown(SessionEntry s, HistoryData d, Func<uint, string> rankName, Func<uint, string> dutyName, Func<string, string> playerLabel)
    {
        var c = Collect(s, d);
        var sb = new StringBuilder();
        sb.Append("### MapParty14 recap: ").Append(Esc(Title(s))).Append("\n\n");
        sb.Append("| | |\n|---|---|\n");
        var maps = N(c.Used.Count) + (c.Used.Count > 0 ? $" ({Owners(c.Used, playerLabel)}; {Grades(c.Used, rankName)})" : "");
        Cell(sb, "Maps", maps);
        Cell(sb, "Portals", $"{N(c.Sum.All.Portals)}, rate {c.Sum.All.PortalRate.Text}");
        Cell(sb, "Runs", N(c.Runs.Count));
        Cell(sb, "Final room", c.Sum.All.FinalRate.Text);
        Cell(sb, "Cleared", c.Sum.All.ClearRate.Text);
        Cell(sb, "Your gil", N(c.Sum.Gil));
        if (c.Runs.Count > 0)
        {
            sb.Append("\n| Duty | Runs | Stages reached | Final | Cleared |\n|---|---|---|---|---|\n");
            foreach (var g in Duties(c.Runs))
            {
                var runs = g.ToList();
                sb.Append("| ").Append(Esc(dutyName(g.Key)))
                    .Append(" | ").Append(N(runs.Count))
                    .Append(" | ").Append(Esc(string.Join(", ", runs.Select(r => $"{StageText(r)} {Outcome(r)}"))))
                    .Append(" | ").Append(new Rate(runs.Count(r => r.ReachedFinal), runs.Count).Text)
                    .Append(" | ").Append(new Rate(runs.Count(r => r.Cleared), runs.Count).Text)
                    .Append(" |\n");
            }
        }
        return sb.ToString();
    }

    private sealed record Collected(List<MapEntry> Used, List<RunEntry> Runs, RunSummary Sum);

    private static Collected Collect(SessionEntry s, HistoryData d)
    {
        var maps = d.Maps.Where(m => m.SessionId == s.Id && !m.Deleted).ToList();
        var runs = d.Runs.Where(r => r.SessionId == s.Id).OrderBy(r => r.Start).ThenBy(r => r.Id).ToList();
        var sum = RunStats.Summarise(maps, runs, d.Loot.Where(l => l.SessionId == s.Id));
        return new Collected(maps.Where(m => m.Used).ToList(), runs, sum);
    }

    private static string Title(SessionEntry s)
    {
        var label = s.Label.Length > 0 ? s.Label : "Session " + N(s.Id);
        var span = s.Start.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        if (s.End is { } e)
            span += "–" + (e.Date == s.Start.Date ? e.ToString("HH:mm", CultureInfo.InvariantCulture) : e.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
        return $"{label}, {span}";
    }

    private static string Owners(List<MapEntry> used, Func<string, string> playerLabel) =>
        string.Join(", ", used.GroupBy(m => m.Owner)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key is null).ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => $"{(g.Key is { } k ? playerLabel(k) : "unknown")} {N(g.Count())}"));

    private static string Grades(List<MapEntry> used, Func<uint, string> rankName) =>
        string.Join(", ", used.GroupBy(m => m.RankAmbiguous ? null : m.Rank)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key is null).ThenBy(g => g.Key)
            .Select(g => $"{(g.Key is { } r ? rankName(r) : "grade unsure")} {N(g.Count())}"));

    private static IEnumerable<IGrouping<uint, RunEntry>> Duties(List<RunEntry> runs) =>
        runs.GroupBy(r => r.ContentFinderConditionId);

    private static string StageText(RunEntry r) => r.Duty is { } duty ? $"{N(r.StageReached)}/{N(duty.Stages)}" : N(r.StageReached);

    private static string Outcome(RunEntry r) =>
        r.Cleared ? "cleared" : r.Failed ? "failed" : r.Wiped ? "wiped" : r.End is null ? "in progress" : "ended";

    private static void Cell(StringBuilder sb, string name, string value) =>
        sb.Append("| ").Append(name).Append(" | ").Append(Esc(value)).Append(" |\n");

    private static string Esc(string s) => s.Replace("|", "\\|");

    private static string N(long v) => v.ToString("N0", CultureInfo.InvariantCulture);
}
