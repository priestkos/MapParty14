namespace MapParty14.Core;

/// <summary>What the tracker reads and writes. <see cref="HistoryStore"/> implements it; tests use the same store on a temp file.</summary>
public interface ITrackerStore
{
    long StartSession(DateTimeOffset start, string label = "", string? character = null);
    void EndSession(long id, DateTimeOffset end);
    long AddMap(MapEntry m);
    void UpdateMap(MapEntry m);
    long AddRun(RunEntry r);
    void UpdateRun(RunEntry r);
    long AddCheckpoint(CheckpointEntry c);
    long AddLoot(LootEntry l);
    long AddLink(MapLinkEntry l);
    void SetLinkCleared(long id, bool cleared);
    void TouchMember(long sessionId, string player, DateTimeOffset seen);
    List<SessionEntry> Sessions();
    List<MapEntry> Maps(long? sessionId = null, bool includeDeleted = false);
    List<RunEntry> Runs(long? sessionId = null);
    List<CheckpointEntry> Checkpoints(long? runId = null);
    List<MapLinkEntry> Links(DateTimeOffset since);
}

public sealed class TrackerOptions
{
    /// <summary>A session (map night) ends on its own after this long with no map, run or loot.</summary>
    public TimeSpan SessionIdle { get; set; } = TimeSpan.FromHours(2);

    /// <summary>A portal or a dungeon entered within this long of a coffer belongs to that map (Map Party Assist uses 10 min).</summary>
    public TimeSpan PortalWindow { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>A run left open (plugin reload, disconnect) is picked up again when its duty is entered within this long.</summary>
    public TimeSpan ResumeWindow { get; set; } = TimeSpan.FromHours(1);

    /// <summary>Gil and loot this long after a coffer is found count for that map.</summary>
    public TimeSpan CofferLootWindow { get; set; } = TimeSpan.FromMinutes(3);

    /// <summary>A "crumbles into dust" line this close to a coffer is the same map.</summary>
    public TimeSpan CrumbleWindow { get; set; } = TimeSpan.FromSeconds(15);

    public float OwnerRadius { get; set; } = OwnerInference.Radius;

    /// <summary>Clear the owner's posted link once their map is recorded (as Map Party Assist does).</summary>
    public bool ClearLinkWhenDug { get; set; } = true;
}

/// <summary>
/// The map tracker (F1-F11): turns game events into sessions, maps, runs, checkpoints and loot rows. Pure and
/// single-threaded: the plugin calls it from the framework thread with plain values; nothing here touches Dalamud.
/// The window reads <see cref="Version"/> to know when to reload, and the snapshot properties, which are replaced
/// (never mutated) on change.
/// </summary>
public sealed class Tracker
{
    private readonly ITrackerStore store;
    private readonly Func<SpotIndex?> spots;
    private readonly Func<uint, uint?> rankOfItem;
    private readonly Func<uint, uint?> cfcOfInstance;
    private readonly Dictionary<long, MapEntry> sessionMaps = [];
    private readonly HashSet<long> mapsWithRun = [];
    private readonly Dictionary<long, MyMapInfo> myMapAtDig = [];
    private readonly List<(DateTimeOffset Time, uint Item, int Qty)> recentMine = [];
    private readonly Dictionary<string, DateTimeOffset> memberTouched = new(StringComparer.Ordinal);
    private (DateTimeOffset Time, uint? Rank, uint Territory)? pendingCrumble;
    private DateTimeOffset lastActivity;

    public TrackerOptions Options { get; }
    public MapLinkBook Links { get; } = new();
    public SessionEntry? Session { get; private set; }
    public RunEntry? Run { get; private set; }
    public StageState Stage { get; private set; } = StageState.Start;
    public MapEntry? LastMap { get; private set; }
    public CheckpointEntry? LastCheckpoint { get; private set; }

    /// <summary>Your player key ("Name@World"), set by the plugin while logged in.</summary>
    public string? Me { get; set; }

    public IReadOnlyList<string> Members { get; private set; } = [];

    /// <summary>Players seen in the party this session who are no longer in it (F3).</summary>
    public IReadOnlyList<string> RecentMembers { get; private set; } = [];

    /// <summary>Goes up on every change; the window reloads when it moves.</summary>
    public long Version { get; private set; }

    /// <summary>The last thing the tracker did, for the status line (Map Party Assist's status window, F11).</summary>
    public string Status { get; private set; } = "";

    public Tracker(ITrackerStore store, TrackerOptions options, Func<SpotIndex?> spots, Func<uint, uint?> rankOfItem, Func<uint, uint?> cfcOfInstance)
    {
        this.store = store;
        Options = options;
        this.spots = spots;
        this.rankOfItem = rankOfItem;
        this.cfcOfInstance = cfcOfInstance;
    }

    // ---- start-up ----

    /// <summary>
    /// Picks up where the last load left off: the open session (closed instead when it has been idle too long), its
    /// maps, the links posted in the last day, and an open run (resumed if you are still in its duty, else closed).
    /// </summary>
    public void Restore(DateTimeOffset now, uint currentCfc)
    {
        Links.Load(store.Links(now - TimeSpan.FromDays(1)));
        var open = store.Sessions().LastOrDefault(s => s.End is null);
        if (open is not null)
        {
            var maps = store.Maps(open.Id);
            var runs = store.Runs(open.Id);
            var last = new[] { open.Start }
                .Concat(maps.Select(m => m.Time))
                .Concat(runs.Select(r => r.End ?? r.Start))
                .Max();
            if (now - last > Options.SessionIdle && TreasureDuties.FromCfc(currentCfc) is null)
            {
                CloseOpenRuns(runs, last);
                store.EndSession(open.Id, last);
            }
            else
            {
                Session = open;
                lastActivity = last;
                foreach (var m in maps) sessionMaps[m.Id] = m;
                foreach (var r in runs) if (r.MapId is { } id) mapsWithRun.Add(id);
                LastMap = maps.LastOrDefault();
                var openRun = runs.LastOrDefault(r => r.End is null);
                if (openRun is not null)
                {
                    if (openRun.ContentFinderConditionId == currentCfc && now - openRun.Start <= Options.ResumeWindow) Resume(openRun);
                    else CloseOpenRuns([openRun], openRun.Start);
                }
            }
        }
        Changed("Ready.");
    }

    private void CloseOpenRuns(IEnumerable<RunEntry> runs, DateTimeOffset end)
    {
        foreach (var r in runs.Where(r => r.End is null))
        {
            var cps = store.Checkpoints(r.Id);
            store.UpdateRun(r with { End = cps.Count > 0 ? cps.Max(c => c.Time) : end });
        }
    }

    private void Resume(RunEntry run)
    {
        Run = run;
        var duty = run.Duty!;
        var st = new StageState(run.StageReached, 0, run.Cleared, run.Failed);
        var cps = store.Checkpoints(run.Id);
        var passes = cps.Count(c => c.Kind is CheckpointKind.Cleared or CheckpointKind.Retreat
                                     || (c.Kind == CheckpointKind.FeverEnd && duty.Shape == DutyShape.Slots));
        Stage = st with { Passes = passes };
        LastCheckpoint = cps.LastOrDefault();
    }

    // ---- sessions ----

    public SessionEntry StartSession(DateTimeOffset t, string label = "")
    {
        if (Session is not null) return Session;
        var id = store.StartSession(t, label, Me);
        Session = new SessionEntry(id, t, null, label, Me);
        lastActivity = t;
        foreach (var m in Members) TouchMember(m, t, force: true);
        Changed("Map night started.");
        return Session;
    }

    /// <summary>Ends the map night (Map Party Assist's "Clear All", F9): its maps leave the tracker and stay in the history.</summary>
    public void EndSession(DateTimeOffset t)
    {
        if (Session is null) return;
        if (Run is not null) LeftDuty(t);
        store.EndSession(Session.Id, t);
        Session = null;
        sessionMaps.Clear();
        mapsWithRun.Clear();
        myMapAtDig.Clear();
        memberTouched.Clear();
        LastMap = null;
        RecentMembers = [];
        Changed("Map night ended.");
    }

    private long EnsureSession(DateTimeOffset t) => (Session ?? StartSession(t)).Id;

    // ---- party ----

    /// <summary>The current party (player keys). Called about once a second.</summary>
    public void Party(DateTimeOffset t, IReadOnlyList<string> members)
    {
        var changed = members.Count != Members.Count || members.Where((m, i) => m != Members[i]).Any();
        if (changed)
        {
            var recent = RecentMembers.Concat(Members).Where(p => !members.Contains(p)).Distinct().ToList();
            Members = members.ToList();
            RecentMembers = Session is null ? [] : recent;
            Version++;
        }
        if (Session is null) return;
        foreach (var m in members) TouchMember(m, t, force: changed);
    }

    private void TouchMember(string player, DateTimeOffset t, bool force)
    {
        if (Session is null) return;
        if (!force && memberTouched.TryGetValue(player, out var last) && t - last < TimeSpan.FromMinutes(1)) return;
        memberTouched[player] = t;
        store.TouchMember(Session.Id, player, t);
    }

    // ---- links ----

    /// <summary>A map link posted in chat. Returns false when it was ignored.</summary>
    public bool LinkPosted(MapLinkEntry link)
    {
        if (!Links.Post(link)) return false;
        Links.AssignId(link.Player, store.AddLink(link));
        Changed($"Map link from {Players.Name(link.Player)}.");
        return true;
    }

    public void ClearLink(string player)
    {
        if (Links.Clear(player) is { } old) { store.SetLinkCleared(old.Id, true); Changed($"Cleared {Players.Name(player)}'s link."); }
    }

    public void RestoreLink(string player)
    {
        if (!Links.Restore(player)) return;
        if (Links.Of(player) is { } l) store.SetLinkCleared(l.Id, false);
        Changed($"Restored {Players.Name(player)}'s link.");
    }

    public void ClearAllLinks()
    {
        foreach (var l in Links.Snapshot) store.SetLinkCleared(l.Id, true);
        Links.ClearAll();
        Changed("All links cleared.");
    }

    // ---- maps ----

    /// <summary>
    /// "You discover a treasure coffer!" (or a teleportation portal): one map used. <paramref name="x"/>/<paramref name="z"/>
    /// is where you stand; <paramref name="mine"/> is your own map as the game reported it just before.
    /// </summary>
    public MapEntry CofferFound(DateTimeOffset t, uint territory, float? x, float? z, bool portal, MyMapInfo? mine)
    {
        var sid = EnsureSession(t);
        var g = OwnerInference.Guess(territory, x, z, Links, Me, mine, spots(), Options.OwnerRadius);
        var map = new MapEntry(0, sid, t, g.Owner, g.Inferred, g.Rank, g.RankInferred, territory,
            Deciphered: Me is not null && Players.Same(g.Owner, Me) && !g.Inferred, Used: true, Portal: portal,
            RankCandidates: g.RankCandidates, X: x, Z: z);
        if (pendingCrumble is { } pc && t - pc.Time <= Options.CrumbleWindow && Me is not null)
        {
            map = map with { Owner = Me, OwnerInferred = false, Deciphered = true, Rank = pc.Rank ?? map.Rank, RankInferred = pc.Rank is null && map.RankInferred, RankCandidates = pc.Rank is null ? map.RankCandidates : null };
            pendingCrumble = null;
        }
        map = map with { Id = store.AddMap(map) };
        Remember(map);
        if (mine is not null) myMapAtDig[map.Id] = mine;
        if (Options.ClearLinkWhenDug && map.Owner is { } owner) ClearOwnLink(owner);
        lastActivity = t;
        Changed($"Map recorded: {Who(map)} ({g.Reason}).");
        return map;
    }

    /// <summary>
    /// A few seconds after a coffer: is your own map still held? If the coffer was put down as yours and you still
    /// hold the same map, it was someone else's (guessed again without yours); if it was not put down as yours but
    /// your map is gone and its spot was where you dug, it was yours.
    /// </summary>
    public void ConfirmMyMap(long mapId, MyMapInfo? nowHeld)
    {
        if (!sessionMaps.TryGetValue(mapId, out var map) || !myMapAtDig.Remove(mapId, out var before) || Me is null) return;
        var stillHeld = nowHeld is not null && nowHeld.Rank == before.Rank && MathF.Abs(nowHeld.X - before.X) < 1 && MathF.Abs(nowHeld.Z - before.Z) < 1;
        var mineNow = Players.Same(map.Owner, Me) && !map.OwnerInferred;
        if (mineNow && stillHeld && map.X is { } x && map.Z is { } z)
        {
            var g = OwnerInference.Guess(map.TerritoryId, x, z, Links, Me, null, spots(), Options.OwnerRadius);
            Update(map with { Owner = g.Owner, OwnerInferred = g.Inferred, Rank = g.Rank, RankInferred = g.RankInferred, RankCandidates = g.RankCandidates, Deciphered = false });
            if (Options.ClearLinkWhenDug && g.Owner is { } o) ClearOwnLink(o);
            Changed($"Your map is still in your bag: last map put down as {Who(sessionMaps[mapId])}.");
        }
        else if (!mineNow && !stillHeld && before.TerritoryId == map.TerritoryId && map.X is { } mx && map.Z is { } mz
                 && MathF.Sqrt((before.X - mx) * (before.X - mx) + (before.Z - mz) * (before.Z - mz)) <= Options.OwnerRadius)
        {
            Update(map with { Owner = Me, OwnerInferred = false, Rank = before.Rank, RankInferred = false, RankCandidates = null, Deciphered = true });
            Changed("Your map was used up: last map is yours.");
        }
    }

    /// <summary>"&lt;map&gt; crumbles into dust.": your own map was used. Before or after its coffer line.</summary>
    public void MapCrumbled(DateTimeOffset t, uint itemId, uint territory)
    {
        var rank = rankOfItem(itemId);
        if (LastMap is { } last && t - last.Time <= Options.CrumbleWindow && !last.Manual && Me is not null && (last.Owner is null || last.OwnerInferred || Players.Same(last.Owner, Me)))
        {
            Update(last with { Owner = Me, OwnerInferred = false, Deciphered = true, Rank = rank ?? last.Rank, RankInferred = rank is null && last.RankInferred, RankCandidates = rank is null ? last.RankCandidates : null });
            myMapAtDig.Remove(last.Id);
            Changed("Your map crumbled: last map is yours.");
            return;
        }
        pendingCrumble = (t, rank, territory);
    }

    /// <summary>"A portal has appeared.": the last map gave a portal to <paramref name="instanceContent"/>'s duty.</summary>
    public void PortalAppeared(DateTimeOffset t, uint instanceContent, uint territory)
    {
        var cfc = cfcOfInstance(instanceContent);
        if (LastMap is { } last && t - last.Time <= Options.PortalWindow)
        {
            Update(last with { Portal = true, DutyCfc = cfc ?? last.DutyCfc });
            lastActivity = t;
            Changed($"Portal from {Who(LastMap!)}.");
            return;
        }
        // A portal with no coffer seen (the plugin was loaded late): still one map, owner unknown.
        var sid = EnsureSession(t);
        var map = new MapEntry(0, sid, t, null, false, null, false, territory, false, true, true, DutyCfc: cfc);
        Remember(map with { Id = store.AddMap(map) });
        lastActivity = t;
        Changed("Portal seen without its coffer: map recorded, owner unknown.");
    }

    // ---- runs ----

    /// <summary>A treasure dungeon was entered (or the plugin loaded inside one).</summary>
    public void DutyEntered(DateTimeOffset t, uint cfc)
    {
        var duty = TreasureDuties.FromCfc(cfc);
        if (duty is null) return;
        if (Run is { } open)
        {
            if (open.ContentFinderConditionId == cfc && open.End is null && t - open.Start <= Options.ResumeWindow) return;
            LeftDuty(t);
        }
        var sid = EnsureSession(t);
        MapEntry? map = null;
        if (LastMap is { } last && t - last.Time <= Options.PortalWindow && !mapsWithRun.Contains(last.Id))
        {
            map = last with { Portal = true, DutyCfc = last.DutyCfc ?? cfc };
            if (map != last) Update(map);
            mapsWithRun.Add(map.Id);
        }
        var run = new RunEntry(0, map?.Id, sid, cfc, t, null, 1, false, 0, Owner: map?.Owner);
        Run = run with { Id = store.AddRun(run) };
        Stage = StageState.Start;
        LastCheckpoint = null;
        lastActivity = t;
        Changed($"{duty.Name} entered{(map is null ? " (no map matched)" : "")}.");
    }

    public void DutyCompleted(DateTimeOffset t)
    {
        if (Run is not { Duty: { } duty } run) return;
        Stage = Stage.Completed(duty);
        Checkpoint(t, CheckpointKind.Completed);
        Save(run, t);
        Changed($"{duty.Name} cleared.");
    }

    public void DutyWiped(DateTimeOffset t)
    {
        if (Run is not { } run) return;
        Run = run with { Wiped = true };
        Checkpoint(t, CheckpointKind.Wiped);
        Save(Run, t);
        Changed("Party wiped.");
    }

    /// <summary>You left the dungeon's zone (not a logout): the run is over.</summary>
    public void LeftDuty(DateTimeOffset t)
    {
        if (Run is not { } run) return;
        Save(run with { End = t }, t);
        Run = null;
        Stage = StageState.Start;
        LastCheckpoint = null;
        lastActivity = t;
        Changed("Left the dungeon.");
    }

    // ---- log signals (duty progress, gil, currency, loot list) ----

    public void Signal(DateTimeOffset t, LogSignal s)
    {
        switch (s.Kind)
        {
            case SignalKind.Gil:
                AddLootRow(t, 1, false, (int)Math.Min(s.Arg, int.MaxValue), Me, mine: true, dropped: false);
                return;
            case SignalKind.Currency:
                if (IsDuplicateMine(t, s.Arg, (int)s.Arg2)) return;
                AddLootRow(t, s.Arg, false, (int)Math.Max(1, s.Arg2), Me, mine: true, dropped: false);
                return;
            case SignalKind.LootListed:
                var (item, hq) = LogSignals.SplitHq(s.Arg);
                AddLootRow(t, item, hq, (int)Math.Max(1, s.Arg2), null, mine: false, dropped: true);
                return;
        }

        if (Run is not { Duty: { } duty } run) return;
        var before = Stage;
        Stage = Stage.Apply(duty, s);
        switch (s.Kind)
        {
            case SignalKind.GateOpened: Checkpoint(t, CheckpointKind.Gate); break;
            case SignalKind.StageCleared: Checkpoint(t, CheckpointKind.Cleared, stage: before.Stage); break;
            case SignalKind.StageRetreat: Checkpoint(t, CheckpointKind.Retreat, stage: before.Stage); break;
            case SignalKind.Summon: Checkpoint(t, CheckpointKind.Summon, s.Tier, s.Arg, s.Saved); break;
            case SignalKind.FeverStart: Checkpoint(t, CheckpointKind.Fever); break;
            case SignalKind.FeverEnd: Checkpoint(t, CheckpointKind.FeverEnd, stage: before.Stage); break;
            case SignalKind.Ejected:
            case SignalKind.DutyEnded:
                if (!before.Failed && !before.Cleared) Checkpoint(t, CheckpointKind.Failed);
                break;
            default: return;
        }
        Save(run, t);
        Changed(s.Kind switch
        {
            SignalKind.Summon => $"Stage {Stage.Stage}: {s.Tier} summon{(s.Saved ? " (saved)" : "")}.",
            SignalKind.Ejected or SignalKind.DutyEnded => $"Run over at stage {Stage.Stage}.",
            _ => $"Stage {Stage.Stage} of {duty.Stages}.",
        });
    }

    /// <summary>A loot line from chat: <paramref name="recipient"/> obtained an item. Your own lines have <paramref name="mine"/> set.</summary>
    public void Loot(DateTimeOffset t, string? recipient, bool mine, uint item, bool hq, int qty)
    {
        if (item <= 1) return; // gil comes from its own LogMessage
        if (mine && IsDuplicateMine(t, item, qty)) return;
        AddLootRow(t, item, hq, Math.Max(1, qty), mine ? Me : recipient, mine, dropped: false);
    }

    private bool IsDuplicateMine(DateTimeOffset t, uint item, int qty)
    {
        recentMine.RemoveAll(r => t - r.Time > TimeSpan.FromSeconds(3));
        var hit = recentMine.FindIndex(r => r.Item == item && r.Qty == qty);
        if (hit >= 0) { recentMine.RemoveAt(hit); return true; }
        recentMine.Add((t, item, qty));
        return false;
    }

    private void AddLootRow(DateTimeOffset t, uint item, bool hq, int qty, string? recipient, bool mine, bool dropped)
    {
        long? runId = Run?.Id;
        long? mapId = Run?.MapId;
        if (runId is null)
        {
            if (LastMap is not { } last || t - last.Time > Options.CofferLootWindow) return; // not map loot
            mapId = last.Id;
        }
        var sid = EnsureSession(t);
        store.AddLoot(new LootEntry(0, sid, mapId, runId, t, item, hq, qty, recipient, mine, dropped));
        if (item == 1 && mine && Run is { } run) Save(run with { Gil = run.Gil + qty }, t);
        lastActivity = t;
        Version++;
    }

    // ---- manual edits (F2) ----

    public MapEntry AddManualMap(DateTimeOffset t, string? owner, uint territory)
    {
        var sid = EnsureSession(t);
        var map = new MapEntry(0, sid, t, owner, false, null, false, territory, false, true, false, Manual: true);
        map = map with { Id = store.AddMap(map) };
        Remember(map);
        lastActivity = t;
        Changed($"Map added by hand for {(owner is null ? "nobody" : Players.Name(owner))}.");
        return map;
    }

    public void Reassign(MapEntry map, string? owner)
    {
        Update(map with { Owner = owner, OwnerInferred = false, Deciphered = Me is not null && Players.Same(owner, Me) && map.Deciphered });
        if (owner is not null && LastMap?.Id == map.Id) ClearOwnLink(owner);
        foreach (var r in store.Runs(map.SessionId).Where(r => r.MapId == map.Id))
        {
            var u = r with { Owner = owner };
            store.UpdateRun(u);
            if (Run?.Id == r.Id) Run = u;
        }
        Changed($"Map given to {(owner is null ? "nobody" : Players.Name(owner))}.");
    }

    public void SetPortal(MapEntry map, bool portal)
    {
        Update(map with { Portal = portal });
        Changed(portal ? "Marked as portal." : "Portal mark removed.");
    }

    public void SetRank(MapEntry map, uint? rank)
    {
        Update(map with { Rank = rank, RankInferred = false, RankCandidates = null });
        Changed("Map grade set by hand.");
    }

    public void Delete(MapEntry map, bool deleted = true)
    {
        Update(map with { Deleted = deleted });
        if (deleted) { sessionMaps.Remove(map.Id); if (LastMap?.Id == map.Id) LastMap = sessionMaps.Values.OrderBy(m => m.Time).LastOrDefault(); }
        Changed(deleted ? "Map deleted." : "Map restored.");
    }

    /// <summary>The newest map of the session that is not deleted (Map Party Assist's "delete last").</summary>
    public MapEntry? NewestMap => sessionMaps.Values.Where(m => !m.Deleted).OrderBy(m => m.Time).LastOrDefault();

    // ---- time ----

    /// <summary>Called about once a second.</summary>
    public void Tick(DateTimeOffset t)
    {
        if (pendingCrumble is { } pc && t - pc.Time > Options.CrumbleWindow)
        {
            // Your map crumbled but no coffer line followed: still one of your maps used.
            pendingCrumble = null;
            if (Me is not null)
            {
                var sid = EnsureSession(pc.Time);
                var map = new MapEntry(0, sid, pc.Time, Me, false, pc.Rank, false, pc.Territory, true, true, false);
                Remember(map with { Id = store.AddMap(map) });
                lastActivity = pc.Time;
                Changed("Your map crumbled: recorded.");
            }
        }
        if (Session is not null && Run is null && t - lastActivity > Options.SessionIdle)
        {
            EndSession(lastActivity);
            Status = $"Map night ended after {Options.SessionIdle.TotalHours:0.#} h without a map.";
        }
    }

    // ---- helpers ----

    private void Remember(MapEntry map)
    {
        sessionMaps[map.Id] = map;
        if (LastMap is null || map.Time >= LastMap.Time) LastMap = map;
    }

    private void Update(MapEntry map)
    {
        store.UpdateMap(map);
        if (map.SessionId == Session?.Id && !map.Deleted) sessionMaps[map.Id] = map;
        if (LastMap?.Id == map.Id) LastMap = map;
        if (Run is { } run && run.MapId == map.Id && run.Owner != map.Owner) { Run = run with { Owner = map.Owner }; store.UpdateRun(Run); }
    }

    private void ClearOwnLink(string owner)
    {
        foreach (var l in Links.Snapshot.Where(l => Players.Same(l.Player, owner)).ToList())
        {
            Links.Clear(l.Player);
            store.SetLinkCleared(l.Id, true);
        }
    }

    private void Checkpoint(DateTimeOffset t, CheckpointKind kind, SummonTier tier = SummonTier.None, uint bnpc = 0, bool saved = false, int? stage = null)
    {
        if (Run is not { } run) return;
        var c = new CheckpointEntry(0, run.Id, t, stage ?? Stage.Stage, kind, tier, bnpc, saved);
        LastCheckpoint = c with { Id = store.AddCheckpoint(c) };
    }

    private void Save(RunEntry run, DateTimeOffset t)
    {
        var u = run with { StageReached = Stage.Stage, Cleared = Stage.Cleared, Failed = Stage.Failed };
        store.UpdateRun(u);
        Run = u.End is null ? u : null;
        lastActivity = t;
    }

    private string Who(MapEntry m) => m.Owner is null ? "owner unknown" : Players.Name(m.Owner) + (m.OwnerInferred ? " (inferred)" : "");

    private void Changed(string status)
    {
        Status = status;
        Version++;
    }

    /// <summary>The session's maps, oldest first, deleted ones left out.</summary>
    public IReadOnlyList<MapEntry> SessionMaps => sessionMaps.Values.Where(m => !m.Deleted).OrderBy(m => m.Time).ToList();
}
