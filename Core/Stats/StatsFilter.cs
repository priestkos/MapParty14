namespace MapParty14.Core;

/// <summary>
/// The stats window's filters (F13, F18), applied to a whole <see cref="HistoryData"/> at once. Mirrors the filter
/// set of Map Party Assist (Settings/FilterConfiguration.cs, applied in Windows/StatsWindow.cs Refresh): each filter
/// narrows maps and runs on its own terms, the way MPA does, so a map filter (zone, grade) touches maps only and the
/// duty and full-clear filters touch runs only, unless <see cref="RunsFollowMaps"/> is set. Every condition left at
/// its default does nothing; all set conditions must hold (AND).
/// </summary>
public sealed record StatsFilter
{
    /// <summary>
    /// Inclusive lower time bound: maps by <see cref="MapEntry.Time"/>, runs by <see cref="RunEntry.Start"/>, loot
    /// rows by their own time when they belong to no run or map, sessions when they overlap the range (a session with no
    /// end overlaps everything after its start). Null = open.
    /// MPA's custom range is exclusive on both ends (StatsWindow.cs); inclusive From is chosen here.
    /// </summary>
    public DateTimeOffset? From { get; init; }

    /// <summary>Exclusive upper time bound, on the same times as <see cref="From"/>. Null = open.</summary>
    public DateTimeOffset? To { get; init; }

    /// <summary>
    /// Duties (ContentFinderCondition ids) whose runs are kept; null = all. Like MPA's DutyFilter (StatsWindow.cs)
    /// it narrows runs only: maps stay, whatever duty their portal led to.
    /// </summary>
    public IReadOnlySet<uint>? Duties { get; init; }

    /// <summary>
    /// Map territory ids whose maps are kept (the UI groups zones by expansion, as MPA's MapFilter.cs groups maps by
    /// the expansion of the zone they were recorded in); null = all. Narrows maps only, as in MPA, unless
    /// <see cref="RunsFollowMaps"/>.
    /// </summary>
    public IReadOnlySet<uint>? Zones { get; init; }

    /// <summary>
    /// Map grades (TreasureHuntRank ids): a map is kept when its <see cref="MapEntry.Rank"/> or any of its
    /// <see cref="MapEntry.Candidates"/> is in the set; a map with no grade at all is dropped. Null = all. MPA has no
    /// grade filter; this one is chosen here and scoped like <see cref="Zones"/> (maps only unless
    /// <see cref="RunsFollowMaps"/>).
    /// </summary>
    public IReadOnlySet<uint>? Ranks { get; init; }

    /// <summary>
    /// When true, the map conditions <see cref="Zones"/> and <see cref="Ranks"/> also narrow runs: a run is kept only
    /// when its map passes them, and a run with no known map only when both are null. Off by default because MPA's
    /// map filter leaves duty results alone (StatsWindow.cs). Chosen here; not in the requested API.
    /// </summary>
    public bool RunsFollowMaps { get; init; }

    /// <summary>
    /// Owner text: maps by <see cref="MapEntry.Owner"/>, runs by <see cref="RunEntry.Owner"/> (or, when that is null,
    /// the owner of the run's map — chosen here). A key matches when <see cref="Players.Same"/> holds or, as in MPA's
    /// owner filter (StatsWindow.cs), the key contains the trimmed text, ignoring case. Null or blank = no condition.
    /// </summary>
    public string? Owner { get; init; }

    /// <summary>
    /// Party members who must all appear among a session's <see cref="MemberEntry"/> rows for its maps, runs, loot and
    /// members to be kept (MPA's PartyMemberFilter.cs takes several names and needs every one). Each entry matches
    /// like <see cref="Owner"/>. Null, empty or all-blank = no condition. Requested as one string; widened to a list
    /// for MPA parity.
    /// </summary>
    public IReadOnlyList<string>? WithMembers { get; init; }

    /// <summary>
    /// Only sessions with no member other than the session's own <see cref="SessionEntry.Character"/>
    /// (MPA: Players.Length == 1, StatsWindow.cs). When the character is unknown, a session counts as solo when at
    /// most one distinct player is listed — chosen here.
    /// </summary>
    public bool SoloOnly { get; init; }

    /// <summary>
    /// Only runs that cleared (<see cref="RunEntry.Cleared"/>). Like MPA's ProgressFilter "only clears"
    /// (StatsWindow.cs) it narrows runs only; maps are left alone (the requested API also dropped maps whose run did
    /// not clear; MPA does not, so neither does this).
    /// </summary>
    public bool ClearedOnly { get; init; }

    /// <summary>
    /// Only maps with at least one obtained (not <see cref="LootEntry.Dropped"/>) loot row on that map, and only runs
    /// with at least one obtained loot row on that run (MPA's MiscFilter.cs "Must have loot").
    /// </summary>
    public bool MustHaveLoot { get; init; }

    /// <summary>
    /// Keep maps marked <see cref="MapEntry.Deleted"/>. When false they are dropped, and so is loot that belongs to
    /// them and to no run; their runs stay and count (they keep their MapId). MPA's "Show deleted/incomplete"
    /// (MiscFilter.cs) also hides unfinished runs; that half is left out here on purpose so a run still in progress
    /// counts live.
    /// </summary>
    public bool IncludeDeleted { get; init; }

    /// <summary>
    /// F18: only sessions recorded by this character (<see cref="SessionEntry.Character"/>, compared with
    /// <see cref="Players.Same"/>). MPA's "current character only" checks that the player was in the duty or map
    /// party (StatsWindow.cs); recorded-by is the closest thing this history keeps. Null or blank = no condition.
    /// </summary>
    public string? Character { get; init; }

    /// <summary>
    /// With <see cref="Character"/> set, sessions whose character is unknown (recorded before schema 2) still pass when
    /// true. Ignored when <see cref="Character"/> is not set.
    /// </summary>
    public bool IncludeUnknownCharacter { get; init; } = true;

    /// <summary>
    /// True when no condition is set beyond the defaults (deleted maps hidden, unknown characters included). Even then
    /// <see cref="Apply"/> drops deleted maps.
    /// </summary>
    public bool IsEmpty =>
        From is null && To is null && Duties is null && Zones is null && Ranks is null && !RunsFollowMaps
        && Blank(Owner) && Members.Count == 0 && !SoloOnly && !ClearedOnly && !MustHaveLoot && !IncludeDeleted
        && Blank(Character);

    /// <summary>
    /// A filtered copy of <paramref name="d"/>. Sessions are kept when they pass the session conditions (character,
    /// members, solo) and overlap the time range; maps and runs when their session passes and their own conditions
    /// hold; checkpoints follow their run; loot follows its run, else its map, else its session plus the time range;
    /// members follow their session. A map or run whose session is not in <paramref name="d"/> passes the session
    /// conditions only when none is set. Order is preserved.
    /// </summary>
    public HistoryData Apply(HistoryData d)
    {
        var membersBySession = d.Members.GroupBy(m => m.SessionId).ToDictionary(g => g.Key, g => g.ToList());
        var sessionById = d.Sessions.GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.First());
        var sessionConditions = !Blank(Character) || Members.Count > 0 || SoloOnly;

        bool SessionOk(long id) => sessionById.TryGetValue(id, out var s)
            ? SessionPasses(s, membersBySession.GetValueOrDefault(id) ?? [])
            : !sessionConditions;

        var obtained = d.Loot.Where(l => !l.Dropped).ToList();
        var lootMaps = obtained.Where(l => l.MapId is not null).Select(l => l.MapId!.Value).ToHashSet();
        var lootRuns = obtained.Where(l => l.RunId is not null).Select(l => l.RunId!.Value).ToHashSet();
        var mapById = d.Maps.GroupBy(m => m.Id).ToDictionary(g => g.Key, g => g.First());

        var maps = d.Maps.Where(m =>
            SessionOk(m.SessionId)
            && InRange(m.Time)
            && MapConditions(m)
            && (Blank(Owner) || Matches(m.Owner, Owner!))
            && (IncludeDeleted || !m.Deleted)
            && (!MustHaveLoot || lootMaps.Contains(m.Id))).ToList();

        var runs = d.Runs.Where(r =>
        {
            var map = r.MapId is { } mid ? mapById.GetValueOrDefault(mid) : null;
            return SessionOk(r.SessionId)
                && InRange(r.Start)
                && (Duties is null || Duties.Contains(r.ContentFinderConditionId))
                && (Blank(Owner) || Matches(r.Owner ?? map?.Owner, Owner!))
                && (!ClearedOnly || r.Cleared)
                && (!MustHaveLoot || lootRuns.Contains(r.Id))
                && (!RunsFollowMaps || (map is null ? Zones is null && Ranks is null : MapConditions(map)));
        }).ToList();

        var mapIds = maps.Select(m => m.Id).ToHashSet();
        var runIds = runs.Select(r => r.Id).ToHashSet();
        var sessions = d.Sessions.Where(s => SessionOk(s.Id) && Overlaps(s)).ToList();
        var sessionIds = sessions.Select(s => s.Id).ToHashSet();

        var loot = d.Loot.Where(l =>
            l.RunId is { } rid ? runIds.Contains(rid)
            : l.MapId is { } mid ? mapIds.Contains(mid)
            : SessionOk(l.SessionId) && InRange(l.Time)).ToList();

        return new HistoryData(
            sessions,
            maps,
            runs,
            d.Checkpoints.Where(c => runIds.Contains(c.RunId)).ToList(),
            loot,
            d.Members.Where(m => sessionIds.Contains(m.SessionId)).ToList());
    }

    private IReadOnlyList<string> Members => WithMembers?.Where(m => !Blank(m)).ToList() ?? [];

    private bool SessionPasses(SessionEntry s, IReadOnlyList<MemberEntry> members)
    {
        if (!Blank(Character) && (s.Character is null ? !IncludeUnknownCharacter : !Players.Same(s.Character, Character)))
            return false;
        foreach (var wanted in Members)
            if (!members.Any(m => Matches(m.Player, wanted)))
                return false;
        if (SoloOnly)
        {
            var solo = s.Character is { } me
                ? members.All(m => Players.Same(m.Player, me))
                : members.Select(m => m.Player).Distinct(StringComparer.Ordinal).Count() <= 1;
            if (!solo) return false;
        }
        return true;
    }

    private bool MapConditions(MapEntry m) =>
        (Zones is null || Zones.Contains(m.TerritoryId))
        && (Ranks is null || (m.Rank is { } r && Ranks.Contains(r)) || m.Candidates.Any(Ranks.Contains));

    private bool InRange(DateTimeOffset t) => (From is null || t >= From) && (To is null || t < To);

    // A session with no end (still open, or never closed) overlaps everything after its start: chosen here.
    private bool Overlaps(SessionEntry s) => (To is null || s.Start < To) && (From is null || s.End is null || s.End >= From);

    // Windows/StatsWindow.cs (MPA): owner and party member filters match by "contains, ignore case".
    private static bool Matches(string? key, string wanted) =>
        key is not null && (Players.Same(key, wanted.Trim()) || key.Contains(wanted.Trim(), StringComparison.OrdinalIgnoreCase));

    private static bool Blank(string? s) => string.IsNullOrWhiteSpace(s);
}
