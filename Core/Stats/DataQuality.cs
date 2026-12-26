namespace MapParty14.Core;

/// <summary>What is doubtful or missing about one recorded map or run (N9 data-quality panel).</summary>
public enum IssueKind
{
    /// <summary>A map with no owner: nobody could be matched to the dig.</summary>
    OwnerUnknown,
    /// <summary>A map whose owner was matched from the dig spot (nearest posted map link), not read from the game.</summary>
    OwnerInferred,
    /// <summary>A map with no grade.</summary>
    GradeUnknown,
    /// <summary>A map whose dig spot fits more than one grade.</summary>
    GradeAmbiguous,
    /// <summary>A run with no map, or whose map is missing or deleted: it counts in "all maps" only.</summary>
    RunWithoutMap,
    /// <summary>A map that opened a portal but has no run recorded for it.</summary>
    PortalWithoutRun,
    /// <summary>A run that never ended although it started more than <see cref="DataQuality.OpenRunAfter"/> ago.</summary>
    OpenRun,
}

/// <summary>
/// One doubtful record. <see cref="MapId"/> and/or <see cref="RunId"/> point at it; <see cref="Time"/> is the map's dig
/// time or the run's start; <see cref="Detail"/> is a short English explanation for the panel.
/// </summary>
public sealed record QualityIssue(IssueKind Kind, long? MapId, long? RunId, DateTimeOffset Time, string Detail);

/// <summary>
/// Finds the records whose numbers the stats cannot fully trust, so the user can fix them by hand. MPA has no such
/// panel; every rule here is chosen here.
/// </summary>
public static class DataQuality
{
    /// <summary>How old a run with no end must be before it counts as left open (2 hours, chosen here).</summary>
    public static readonly TimeSpan OpenRunAfter = TimeSpan.FromHours(2);

    /// <summary>
    /// Every issue in <paramref name="d"/>. Deleted maps are ignored (a run whose map was deleted is RunWithoutMap).
    /// Per map: OwnerUnknown (no owner), OwnerInferred, GradeUnknown (no grade), GradeAmbiguous (more than one
    /// candidate grade), PortalWithoutRun (Portal set and no run has its id). Per run: RunWithoutMap (no map id, or the
    /// id is not a live map), OpenRun (no end and start more than 2 h before <paramref name="now"/>). One record can
    /// give several issues. Newest first; ties by kind, then map id, then run id.
    /// </summary>
    public static IReadOnlyList<QualityIssue> Find(HistoryData d, DateTimeOffset now)
    {
        var issues = new List<QualityIssue>();
        var maps = d.Maps.Where(m => !m.Deleted).ToList();
        var mapIds = maps.Select(m => m.Id).ToHashSet();
        var runMapIds = d.Runs.Where(r => r.MapId is not null).Select(r => r.MapId!.Value).ToHashSet();

        foreach (var m in maps)
        {
            if (m.Owner is null)
                issues.Add(new(IssueKind.OwnerUnknown, m.Id, null, m.Time, "Owner unknown"));
            else if (m.OwnerInferred)
                issues.Add(new(IssueKind.OwnerInferred, m.Id, null, m.Time, $"Owner {m.Owner} matched from the dig spot"));
            if (m.Rank is null && m.Candidates.Count == 0)
                issues.Add(new(IssueKind.GradeUnknown, m.Id, null, m.Time, "Grade unknown"));
            else if (m.RankAmbiguous)
                issues.Add(new(IssueKind.GradeAmbiguous, m.Id, null, m.Time, $"Grade is one of {string.Join(", ", m.Candidates)}"));
            if (m.Portal && !runMapIds.Contains(m.Id))
                issues.Add(new(IssueKind.PortalWithoutRun, m.Id, null, m.Time, "Portal opened, no run recorded"));
        }

        foreach (var r in d.Runs)
        {
            if (r.MapId is not { } mid)
                issues.Add(new(IssueKind.RunWithoutMap, null, r.Id, r.Start, "Run has no map"));
            else if (!mapIds.Contains(mid))
                issues.Add(new(IssueKind.RunWithoutMap, mid, r.Id, r.Start, $"Run's map {mid} is missing or deleted"));
            if (r.End is null && now - r.Start > OpenRunAfter)
                issues.Add(new(IssueKind.OpenRun, r.MapId, r.Id, r.Start, "Run never ended"));
        }

        return issues
            .OrderByDescending(i => i.Time)
            .ThenBy(i => i.Kind)
            .ThenBy(i => i.MapId ?? -1)
            .ThenBy(i => i.RunId ?? -1)
            .ToList();
    }
}
