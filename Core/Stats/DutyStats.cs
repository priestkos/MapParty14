namespace MapParty14.Core;

/// <summary>
/// How far runs got into one stage. <see cref="Stage"/> runs from 2 to the duty's stage count (stage 1 is every
/// run, so it is not listed — Map Party Assist's Windows/Summary/DutyProgressSummary.cs "OpenChambers" also starts at
/// the 2nd chamber/summon). <see cref="Reached"/> = runs with <see cref="RunEntry.StageReached"/> at least
/// <see cref="Stage"/>. <see cref="FromTotal"/> = Reached out of all runs; <see cref="FromPrevious"/> = Reached out of
/// the runs that reached the stage before (all runs for stage 2), as MPA's "calculated from previous stage".
/// <see cref="EndedBefore"/> = runs that stopped at the stage before this one (StageReached == Stage − 1), MPA's
/// "Ejected at" count; its rate from the previous stage is EndedBefore out of <c>FromPrevious.Of</c>.
/// </summary>
public sealed record StageStat(int Stage, int Reached, Rate FromTotal, Rate FromPrevious, int EndedBefore);

/// <summary>
/// Summons of one <see cref="SummonTier"/>: <see cref="Count"/> = summon checkpoints of that tier,
/// <see cref="Saved"/> = those of them marked <see cref="CheckpointEntry.Saved"/> (the run was saved from a failed
/// invocation by that summon).
/// </summary>
public sealed record SummonStat(SummonTier Tier, int Count, int Saved);

/// <summary>
/// The stats window's card for one treasure dungeon (F12, F16). Counts over the runs given:
/// <see cref="Runs"/>; <see cref="Clears"/> = <see cref="RunEntry.Cleared"/> and <see cref="ClearRate"/> out of runs;
/// <see cref="FinalRooms"/> = <see cref="RunEntry.ReachedFinal"/> and <see cref="FinalRate"/> out of runs;
/// <see cref="Failed"/> = <see cref="RunEntry.Failed"/>; <see cref="Wipes"/> = <see cref="RunEntry.Wiped"/> (MPA
/// infers wipes from the last checkpoint; this history records them, so the flag is used);
/// <see cref="RunsSinceLastClear"/> and <see cref="ClearSequence"/> as MPA's DutyProgressSummary.cs (see
/// <see cref="DutyStats.For"/>); <see cref="Stages"/> per stage from 2; <see cref="Summons"/> per tier in enum order,
/// only tiers seen; <see cref="Saves"/>, <see cref="Abominations"/>, <see cref="CircleShifts"/> from the summons;
/// <see cref="FeverDreams"/> = fever dream starts; <see cref="Gil"/> = your gil from these runs.
/// </summary>
public sealed record DutyStat(
    TreasureDuty Duty,
    int Runs,
    int Clears,
    Rate ClearRate,
    int FinalRooms,
    Rate FinalRate,
    int Failed,
    int Wipes,
    int RunsSinceLastClear,
    IReadOnlyList<int> ClearSequence,
    IReadOnlyList<StageStat> Stages,
    IReadOnlyList<SummonStat> Summons,
    int Saves,
    int Abominations,
    int CircleShifts,
    int FeverDreams,
    long Gil);

/// <summary>Per-duty statistics for the stats window, from (already filtered) history.</summary>
public static class DutyStats
{
    /// <summary>
    /// The card for <paramref name="duty"/>. Only runs of that duty (by ContentFinderCondition id) count, ordered by
    /// <see cref="RunEntry.Start"/> (then Id); only checkpoints and loot of those runs count.
    /// Clear sequence (Windows/Summary/DutyProgressSummary.cs): walking the runs in order, a counter goes up per run;
    /// at a clear its value (runs since the previous clear, the clearing run included) is appended and it resets, so
    /// <see cref="DutyStat.RunsSinceLastClear"/> is the runs after the last clear, or all runs when none cleared.
    /// Summons: checkpoints of kind <see cref="CheckpointKind.Summon"/> with a tier other than None; fever dreams:
    /// checkpoints of kind <see cref="CheckpointKind.Fever"/>. Gil: when <paramref name="loot"/> is given, the sum of
    /// rows with item 1, <see cref="LootEntry.Mine"/>, not dropped, on one of these runs; otherwise the runs'
    /// <see cref="RunEntry.Gil"/> (MPA sums the duty's own gil, DutyProgressSummary.cs).
    /// </summary>
    public static DutyStat For(TreasureDuty duty, IEnumerable<RunEntry> runs, IEnumerable<CheckpointEntry> checkpoints, IEnumerable<LootEntry>? loot = null)
    {
        var list = runs.Where(r => r.ContentFinderConditionId == duty.ContentFinderConditionId)
            .OrderBy(r => r.Start).ThenBy(r => r.Id).ToList();
        var ids = list.Select(r => r.Id).ToHashSet();
        var cps = checkpoints.Where(c => ids.Contains(c.RunId)).ToList();
        var n = list.Count;

        // Windows/Summary/DutyProgressSummary.cs (MPA): RunsSinceLastClear / ClearSequence.
        var sequence = new List<int>();
        var since = 0;
        foreach (var r in list)
        {
            since++;
            if (!r.Cleared) continue;
            sequence.Add(since);
            since = 0;
        }

        // Windows/Summary/DutyProgressSummary.cs (MPA): OpenChambers / OpenChambersRates / EndChambers.
        var stages = new List<StageStat>();
        var previous = n;
        for (var s = 2; s <= duty.Stages; s++)
        {
            var reached = list.Count(r => r.StageReached >= s);
            var ended = list.Count(r => r.StageReached == s - 1);
            stages.Add(new StageStat(s, reached, new Rate(reached, n), new Rate(reached, previous), ended));
            previous = reached;
        }

        var summons = cps.Where(c => c.Kind == CheckpointKind.Summon && c.Tier != SummonTier.None)
            .GroupBy(c => c.Tier)
            .OrderBy(g => g.Key)
            .Select(g => new SummonStat(g.Key, g.Count(), g.Count(c => c.Saved)))
            .ToList();

        var gil = loot is null
            ? list.Sum(r => r.Gil)
            : loot.Where(l => l.ItemId == 1 && l.Mine && !l.Dropped && l.RunId is { } rid && ids.Contains(rid)).Sum(l => (long)l.Quantity);

        var clears = list.Count(r => r.Cleared);
        var finals = list.Count(r => r.ReachedFinal);
        return new DutyStat(
            duty,
            n,
            clears,
            new Rate(clears, n),
            finals,
            new Rate(finals, n),
            list.Count(r => r.Failed),
            list.Count(r => r.Wiped),
            since,
            sequence,
            stages,
            summons,
            summons.Sum(x => x.Saved),
            summons.Where(x => x.Tier == SummonTier.Abomination).Sum(x => x.Count),
            summons.Where(x => x.Tier == SummonTier.Shift).Sum(x => x.Count),
            cps.Count(c => c.Kind == CheckpointKind.Fever),
            gil);
    }

    /// <summary>
    /// One card per duty that has at least one run in <paramref name="d"/>, in <see cref="TreasureDuties.All"/> order,
    /// with gil from <see cref="HistoryData.Loot"/>. Runs of unknown duties are not shown. Filter first with
    /// <see cref="StatsFilter.Apply"/>.
    /// </summary>
    public static IReadOnlyList<DutyStat> All(HistoryData d)
    {
        var present = d.Runs.Select(r => r.ContentFinderConditionId).ToHashSet();
        return TreasureDuties.All.Where(x => present.Contains(x.ContentFinderConditionId))
            .Select(x => For(x, d.Runs, d.Checkpoints, d.Loot))
            .ToList();
    }
}
