using Dalamud.Game.Command;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;
using MapParty14.Core;
using MapParty14.Game;

namespace MapParty14;

/// <summary>An achievement row with its client-language name and target, and the table's kind/argument.</summary>
public sealed record AchievementRow(AchievementDef Def, string Name, uint Target);

public sealed class Plugin : IDalamudPlugin
{
    private const string CommandName = "/mparty14";

    private readonly IDalamudPluginInterface pluginInterface;
    private readonly ICommandManager commandManager;
    private readonly IChatGui chatGui;
    private readonly IClientState clientState;
    private readonly IPlayerState playerState;
    private readonly IFramework framework;
    private readonly IObjectTable objects;
    private readonly IDataManager data;
    private readonly IGameGui gameGui;
    private readonly IPluginLog log;
    private readonly WindowSystem windowSystem = new("MapParty14");
    private readonly MainWindow window;
    private readonly ZoneWindow zoneWindow;
    private readonly DutyStripWindow stripWindow;
    private long nextSnapshotAt;

    public Configuration Config { get; }

    /// <summary>The history database, or null when it could not be opened (<see cref="StoreError"/> says why).</summary>
    public HistoryStore? Store { get; }
    public string? StoreError { get; }

    public ProbeRecorder Probe { get; }

    /// <summary>The map tracker, or null when the history database could not be opened.</summary>
    public Tracker? Tracker { get; }
    private readonly TrackerHost? trackerHost;
    private readonly Dictionary<uint, uint> rankByItem = [];
    private readonly Outbox outbox = new();
    private readonly IToastGui toastGui;

    /// <summary>Aetherytes with a position, from the Aetheryte and Level sheets (for the route).</summary>
    public IReadOnlyList<AetheryteSpot> Aetherytes { get; private set; } = [];

    /// <summary>What teleports cost (live list from here + the fee formula), refreshed while the route is on screen.</summary>
    public TeleportPrices Teleports { get; private set; } = TeleportPrices.None;

    /// <summary>Bumped whenever <see cref="Teleports"/> or <see cref="Pace"/> changes, so the window can cache the route.</summary>
    public int TravelVersion { get; private set; }

    /// <summary>Set by the window each frame it draws the route.</summary>
    public bool WantRoute { get; set; }
    internal NavigationReads Navigation { get; }

    private readonly ICondition condition;
    private readonly IAetheryteList aetheryteList;
    private FeeMap feeMap = new(new Dictionary<uint, TelepoPoint>(), new Dictionary<byte, TelepoRelayRow>());
    private readonly SpeedMeter speedMeter = new();
    private readonly LoadMeter loadMeter = new();
    private long nextTeleportsAt, nextSpeedSampleAt, speedFromAt, loadStartedAt = -1, nextTravelSaveAt;
    private uint teleportsTerritory, speedTerritory;
    private System.Numerics.Vector3? speedFrom;

    /// <summary>Your speed and loading screen: measured this session, else last measured, else running and 0 s.</summary>
    public TravelPace Pace => new(
        speedMeter.Estimate ?? Config.MeasuredYalmsPerSecond ?? TravelPace.RunYalmsPerSecond,
        speedMeter.Estimate is not null || Config.MeasuredYalmsPerSecond is not null,
        loadMeter.Estimate ?? Config.MeasuredLoadSeconds ?? 0,
        loadMeter.Estimate is not null || Config.MeasuredLoadSeconds is not null);

    public FeeMap FeeSheets => feeMap;

    public PriceService Prices { get; }

    /// <summary>Last chat-button result ("Posted", "Not sent: ..."), for the window.</summary>
    public string ChatNote { get; private set; } = "";
    private readonly Dictionary<uint, uint> cfcByInstance = [];
    public string ProbeFolder { get; }
    public string ExportFolder { get; }

    /// <summary>Latest copy of the game state, taken on the framework thread while the Probe tab is open.</summary>
    public GameSnapshot? Snapshot { get; private set; }
    public bool WantSnapshot { get; set; }

    /// <summary>Completion per achievement id, refreshed every 2 s on the framework thread while the tab is open; null until the game has loaded the list.</summary>
    public IReadOnlyDictionary<uint, bool>? AchievementStatus { get; private set; }
    public bool WantAchievements { get; set; }
    private long nextAchievementsAt;

    public IReadOnlyList<AchievementRow> Achievements { get; }

    private SpotIndex? spots;

    /// <summary>The dig-spot index, built from the client's TreasureSpot and Level sheets on first use.</summary>
    public SpotIndex Spots => spots ??= BuildSpots();

    public Plugin(
        IDalamudPluginInterface pluginInterface,
        ICommandManager commandManager,
        IChatGui chatGui,
        IClientState clientState,
        IPlayerState playerState,
        IFramework framework,
        IObjectTable objects,
        IGameInventory inventory,
        IDutyState dutyState,
        IDataManager data,
        IPartyList partyList,
        IGameGui gameGui,
        IToastGui toastGui,
        ICondition condition,
        IAetheryteList aetheryteList,
        IPluginLog log)
    {
        this.condition = condition;
        this.aetheryteList = aetheryteList;
        this.pluginInterface = pluginInterface;
        Navigation = new(pluginInterface);
        this.commandManager = commandManager;
        this.chatGui = chatGui;
        this.clientState = clientState;
        this.playerState = playerState;
        this.framework = framework;
        this.objects = objects;
        this.data = data;
        this.gameGui = gameGui;
        this.toastGui = toastGui;
        Prices = new PriceService(log);
        this.log = log;

        Config = pluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        Config.Normalize();

        var dir = pluginInterface.GetPluginConfigDirectory();
        ProbeFolder = Path.Combine(dir, "probe");
        ExportFolder = Path.Combine(dir, "exports");
        try
        {
            Store = new HistoryStore(Path.Combine(dir, "history.db"));
        }
        catch (Exception e)
        {
            StoreError = e.Message;
            log.Error(e, "History database could not be opened.");
        }

        Probe = new ProbeRecorder(chatGui, inventory, dutyState, clientState, data, log, CurrentCfc);
        Achievements = LoadAchievements();
        LoadLookups();
        if (Store is not null)
        {
            Tracker = new Tracker(Store, TrackerOptionsFromConfig(), () => Spots, item => rankByItem.TryGetValue(item, out var r) ? r : null,
                ic => cfcByInstance.TryGetValue(ic, out var c) ? c : null);
            Tracker.Links.DontOverwrite = Config.DontOverwriteLinks;
            trackerHost = new TrackerHost(this, Tracker, chatGui, dutyState, clientState, playerState, partyList, objects, log);
            if (Config.Tracking) trackerHost.Attach();
        }

        KosLib.Kos.Mono = pluginInterface.UiBuilder.MonoFontHandle; // section tags; Dalamud owns the handle
        window = new MainWindow(this);
        windowSystem.AddWindow(window);
        zoneWindow = new ZoneWindow(this, window) { IsOpen = true };
        windowSystem.AddWindow(zoneWindow);
        stripWindow = new DutyStripWindow(this) { IsOpen = true };
        windowSystem.AddWindow(stripWindow);

        pluginInterface.UiBuilder.Draw += OnDraw;
        pluginInterface.UiBuilder.OpenMainUi += window.Toggle;
        pluginInterface.UiBuilder.OpenConfigUi += window.Toggle;
        framework.Update += OnUpdate;
        clientState.Logout += OnLogout;

        commandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open MapParty14. /mparty14 probe on|off starts or stops local event logging.",
        });

        if (Config.ProbeOnLoad) StartProbe();
    }

    public void Dispose()
    {
        commandManager.RemoveHandler(CommandName);
        clientState.Logout -= OnLogout;
        framework.Update -= OnUpdate;
        Navigation.Dispose();
        trackerHost?.Dispose();
        if (speedMeter.Estimate is { } speed) Config.MeasuredYalmsPerSecond = speed;
        if (loadMeter.Estimate is { } load) Config.MeasuredLoadSeconds = load;
        if (speedMeter.Estimate is not null || loadMeter.Estimate is not null) SaveConfig();
        outbox.Clear();
        Prices.Dispose();
        pluginInterface.UiBuilder.OpenConfigUi -= window.Toggle;
        pluginInterface.UiBuilder.OpenMainUi -= window.Toggle;
        pluginInterface.UiBuilder.Draw -= OnDraw;
        windowSystem.RemoveAllWindows();
        window.Dispose();
        zoneWindow.Dispose();
        stripWindow.Dispose();
        Probe.Dispose();
        Store?.Dispose();
        KosLib.Kos.Mono = null; // not disposed: the handle is Dalamud's
    }

    public void SaveConfig() => pluginInterface.SavePluginConfig(Config);

    /// <summary>Your player key ("Name@World") once logged in.</summary>
    public string? MyName => Tracker?.Me ?? (playerState.IsLoaded ? playerState.CharacterName : null);

    public uint CurrentTerritory => (uint)clientState.TerritoryType;

    /// <summary>Your position, copied every framework tick (the window reads it in Draw).</summary>
    public System.Numerics.Vector3? MyPosition { get; private set; }
    public bool ReduceMotion => pluginInterface.UiBuilder.ShouldUseReducedMotion;

    public void Echo(string text) => chatGui.Print(new XivChatEntry { Type = XivChatType.Echo, Message = $"[MapParty14] {text}" });

    public void StartProbe()
    {
        try
        {
            Probe.Start(ProbeFolder);
            Echo($"Probe recording to {Probe.Log.FilePath}");
        }
        catch (Exception e)
        {
            log.Error(e, "Probe could not start.");
            Echo($"Probe could not start: {e.Message}");
        }
    }

    public void StopProbe()
    {
        var wasRecording = Probe.Log.Recording;
        var path = Probe.Log.FilePath;
        var stopped = Probe.Stop();
        if (!wasRecording && stopped) return;
        if (stopped) Echo($"Probe stopped: {Probe.Log.Written} lines in {path}");
        else Echo($"Probe shutdown failed: {Probe.Log.Written} lines confirmed in {path}. See the plugin log.");
    }

    /// <summary>"Read my map" (button only): writes the EventItemManager values to the probe and returns them.</summary>
    public string ReadMyMap()
    {
        try
        {
            var r = GameReads.MyMap();
            if (r is null) return "EventItemManager not available.";
            var (rank, sub) = r.Value;
            var name = RankName(rank);
            Probe.Write("my-map", new() { ["rank"] = rank, ["rankName"] = name, ["spotSubKey"] = sub });
            return $"rank {rank} ({name}), spot sub-key {sub}";
        }
        catch (Exception e)
        {
            log.Error(e, "Read my map failed.");
            return $"failed: {e.Message}";
        }
    }

    public string RankName(uint rank) =>
        data.GetExcelSheet<TreasureHuntRank>().TryGetRow(rank, out var r) && r.ItemName.ValueNullable is { } item
            ? item.Name.ExtractText()
            : $"rank {rank}";

    public string DutyName(uint cfc) =>
        data.GetExcelSheet<ContentFinderCondition>().TryGetRow(cfc, out var c) ? c.Name.ExtractText() : TreasureDuties.FromCfc(cfc)?.Name ?? $"duty {cfc}";

    public string TerritoryName(uint id) =>
        data.GetExcelSheet<TerritoryType>().TryGetRow(id, out var t) && t.PlaceName.ValueNullable is { } p ? p.Name.ExtractText() : $"territory {id}";

    /// <summary>Writes a file into the exports folder and returns its path.</summary>
    public string WriteExport(string name, string content)
    {
        Directory.CreateDirectory(ExportFolder);
        var path = Path.Combine(ExportFolder, $"{DateTime.Now:yyyyMMdd-HHmmss}-{name}");
        File.WriteAllText(path, content, new System.Text.UTF8Encoding(true)); // BOM so Excel reads UTF-8 names
        return path;
    }

    public uint CurrentCfc()
    {
        unsafe
        {
            var gm = FFXIVClientStructs.FFXIV.Client.Game.GameMain.Instance();
            return gm is null ? 0u : gm->CurrentContentFinderConditionId;
        }
    }

    private void OnCommand(string command, string args)
    {
        var a = args.Trim().ToLowerInvariant();
        switch (a)
        {
            case "probe on": StartProbe(); break;
            case "probe off": StopProbe(); break;
            case "probe":
                if (Probe.Log.Recording) StopProbe(); else StartProbe();
                break;
            default: window.Toggle(); break;
        }
    }

    private void OnUpdate(IFramework _)
    {
        Probe.Flush();
        MyPosition = objects.LocalPlayer?.Position;
        trackerHost?.Update();
        DrainOutbox();
        var now = Environment.TickCount64;
        try { UpdateTravel(now); }
        catch (Exception e) { log.Error(e, "Travel read failed; the route keeps its last prices."); nextTeleportsAt = now + 30000; }
        if (WantAchievements && window.IsOpen && now >= nextAchievementsAt)
        {
            nextAchievementsAt = now + 2000;
            try { AchievementStatus = ReadAchievements(); }
            catch (Exception e) { log.Error(e, "Achievement read failed."); WantAchievements = false; }
        }
        if (!WantSnapshot || !window.IsOpen) return;
        if (now < nextSnapshotAt) return;
        nextSnapshotAt = now + 250;
        try { Snapshot = GameReads.Snapshot(clientState, objects); }
        catch (Exception e)
        {
            log.Error(e, "Snapshot failed; live readout paused until the Probe tab is reopened.");
            WantSnapshot = false;
        }
    }

    private void OnLogout(int type, int code)
    {
        Navigation.Reset();
        Probe.Write("logout", new() { ["type"] = type, ["code"] = code });
        StopProbe();
    }

    private void OnDraw()
    {
        KosLib.MaterialKos.Motion = !ReduceMotion;
        windowSystem.Draw();
    }

    private Dictionary<uint, bool>? ReadAchievements()
    {
        if (!GameReads.AchievementsLoaded()) return null;
        var d = new Dictionary<uint, bool>(Achievements.Count);
        foreach (var a in Achievements)
            if (GameReads.AchievementDone(a.Def.Id) is { } done) d[a.Def.Id] = done;
        return d;
    }

    private List<AchievementRow> LoadAchievements()
    {
        var sheet = data.GetExcelSheet<Achievement>();
        var list = new List<AchievementRow>();
        foreach (var def in AchievementTable.All)
        {
            if (!sheet.TryGetRow(def.Id, out var a)) continue;
            list.Add(new AchievementRow(def, a.Name.ExtractText(), a.Data[0].RowId));
        }
        return list;
    }

    // ---- chat, flag, teleport (button presses only) ----

    public bool ChatAllowed => Config.AllowPartyChat && clientState.IsLoggedIn;

    /// <summary>F7: set the flag at a player's link and announce it in party chat with the template.</summary>
    public void AnnounceLink(MapLinkEntry l)
    {
        if (!ChatAllowed) { ChatNote = "Party chat buttons are off (Settings)."; return; }
        var line = ChatLines.Fill(Config.AnnounceTemplate, ChatLines.DefaultAnnounce, l.Player);
        framework.RunOnFrameworkThread(() =>
        {
            if (!GameActions.SetFlag(l.TerritoryId, l.MapId, l.X, l.Z)) { ChatNote = "Could not set the flag."; return; }
            Queue(line);
        });
    }

    /// <summary>N3: set the flag at your own deciphered map's spot and post it to party chat.</summary>
    public void PostMyMap()
    {
        if (!ChatAllowed) { ChatNote = "Party chat buttons are off (Settings)."; return; }
        framework.RunOnFrameworkThread(() =>
        {
            var mine = ReadMyMapInfo();
            if (mine is null || mine.TerritoryId == 0 || !float.IsFinite(mine.X)) { ChatNote = "No deciphered map found (or its spot is not in the sheet)."; return; }
            var map = data.GetExcelSheet<TerritoryType>().TryGetRow(mine.TerritoryId, out var tt) ? tt.Map.RowId : 0u;
            if (!GameActions.SetFlag(mine.TerritoryId, map, mine.X, mine.Z)) { ChatNote = "Could not set the flag."; return; }
            Queue(ChatLines.Fill(Config.MyMapTemplate, ChatLines.DefaultMyMap, Tracker?.Me));
        });
    }

    /// <summary>Puts the flag on a link without posting anything.</summary>
    public void FlagLink(MapLinkEntry l) => framework.RunOnFrameworkThread(() => GameActions.SetFlag(l.TerritoryId, l.MapId, l.X, l.Z));

    /// <summary>N4: teleport to an aetheryte (decision 7: only on click).</summary>
    public void TeleportTo(uint aetheryteId) => framework.RunOnFrameworkThread(() =>
    {
        try { if (!GameActions.Teleport(aetheryteId)) ChatNote = "Teleport refused by the game."; }
        catch (Exception e) { log.Error(e, "Teleport failed."); }
    });

    /// <summary>
    /// Route inputs, framework thread. Your speed: one sample a second while mounted, outside loading screens, in one
    /// zone. Your loading screen: the "between areas" state from start to end. The teleport list: every 2 s (and on a
    /// zone change) while the route is on screen. Measured values are saved at most once a minute.
    /// </summary>
    private void UpdateTravel(long now)
    {
        var between = condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas]
                      || condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas51];
        if (Config.UseRoutePreviews && WantRoute && window.IsOpen && !between && CurrentTerritory != 0 &&
            playerState.IsLoaded && MyPosition is { } pos && Tracker?.Links.Snapshot is { Count: > 0 } links)
            Navigation.Tick(now, CurrentTerritory, pos, links, Spots);
        else Navigation.Reset();

        var changed = false;
        if (between)
        {
            if (loadStartedAt < 0) loadStartedAt = now;
            speedFrom = null;
        }
        else if (loadStartedAt >= 0)
        {
            var before = loadMeter.Count;
            loadMeter.Add((now - loadStartedAt) / 1000.0);
            loadStartedAt = -1;
            changed |= loadMeter.Count != before;
        }

        var mounted = condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.Mounted];
        if (!between && mounted && MyPosition is { } p && now >= nextSpeedSampleAt)
        {
            if (speedFrom is { } from && speedTerritory == CurrentTerritory)
            {
                var before = speedMeter.Count;
                speedMeter.Add(System.Numerics.Vector3.Distance(from, p), (now - speedFromAt) / 1000.0);
                changed |= speedMeter.Count != before;
            }
            speedFrom = p;
            speedFromAt = now;
            speedTerritory = CurrentTerritory;
            nextSpeedSampleAt = now + 1000;
        }
        else if (!mounted)
        {
            speedFrom = null;
        }

        if (WantRoute && !between && (now >= nextTeleportsAt || teleportsTerritory != CurrentTerritory) && CurrentTerritory != 0)
        {
            Teleports = TravelReads.Read(aetheryteList, playerState, objects, CurrentTerritory, feeMap);
            teleportsTerritory = CurrentTerritory;
            nextTeleportsAt = now + 2000;
            changed = true;
        }

        if (!changed) return;
        TravelVersion++;
        if (now < nextTravelSaveAt) return;
        var (speed, load) = (speedMeter.Estimate, loadMeter.Estimate);
        if ((speed is null || speed == Config.MeasuredYalmsPerSecond) && (load is null || load == Config.MeasuredLoadSeconds)) return;
        Config.MeasuredYalmsPerSecond = speed ?? Config.MeasuredYalmsPerSecond;
        Config.MeasuredLoadSeconds = load ?? Config.MeasuredLoadSeconds;
        nextTravelSaveAt = now + 60000;
        SaveConfig();
    }

    private void Queue(string line)
    {
        if (ChatLines.PartyCommand(line) is not { } cmd) { ChatNote = $"Not sent (empty, too long, a line break, or starts with /): {line}"; return; }
        ChatNote = outbox.Enqueue(cmd) ? $"Posting: {line}" : "Not sent: three lines are already waiting.";
    }

    private void DrainOutbox()
    {
        if (outbox.Count == 0) return;
        if (!ChatAllowed) { outbox.Clear(); return; }
        if (outbox.Due(Environment.TickCount64) is not { } cmd) return;
        try
        {
            // The game's sanitiser must leave the whole command as it is; a changed line is dropped, never sent altered.
            if (!GameActions.IsClean(cmd)) { ChatNote = $"Not sent (the game would change it): {cmd}"; return; }
            GameActions.Send(cmd);
            ChatNote = $"Posted: {cmd}";
        }
        catch (Exception e) { log.Error(e, "Sending to party chat failed."); ChatNote = "Sending failed (see /xllog)."; }
    }

    /// <summary>N12: a link was posted. A toast or an Echo line when it is in your zone. Local only.</summary>
    public void OnLinkPosted(MapLinkEntry l)
    {
        if (l.TerritoryId != CurrentTerritory || (Tracker?.Me is { } me && Players.Same(l.Player, me))) return;
        var text = $"{Players.Name(l.Player)} posted a map in your zone ({LinkCoords(l)}).";
        if (Config.ToastLinkInZone) toastGui.ShowNormal(text);
        if (Config.EchoLinkInZone) Echo(text);
    }

    /// <summary>The data centre of your home world, the region Universalis is asked for.</summary>
    public string PriceRegion => playerState.IsLoaded && playerState.HomeWorld.ValueNullable is { } w && w.DataCenter.ValueNullable is { } dc
        ? dc.Name.ExtractText() : "";

    // ---- tracker support ----

    public TrackerOptions TrackerOptionsFromConfig() => new()
    {
        SessionIdle = TimeSpan.FromHours(Config.SessionIdleHours),
        ClearLinkWhenDug = Config.ClearLinkWhenDug,
    };

    /// <summary>Applies changed settings to the running tracker (idle time, link options) and switches tracking on or off.</summary>
    public void ApplyTrackerSettings()
    {
        if (Tracker is null || trackerHost is null) return;
        Tracker.Options.SessionIdle = TimeSpan.FromHours(Config.SessionIdleHours);
        Tracker.Options.ClearLinkWhenDug = Config.ClearLinkWhenDug;
        Tracker.Links.DontOverwrite = Config.DontOverwriteLinks;
        if (Config.Tracking) trackerHost.Attach(); else trackerHost.Detach();
    }

    /// <summary>
    /// Your deciphered map as the game reports it (EventItemManager, a direct call, no hook): grade and where its dig
    /// spot is (TreasureSpot row = grade, subrow = spot sub-key, seen to match your posted link on 2026-12-21).
    /// Null when the game reports grade 0, taken as "no map" (unverified: the sheet also has a row 0).
    /// </summary>
    public MyMapInfo? ReadMyMapInfo()
    {
        var r = GameReads.MyMap();
        if (r is not { } v || v.Rank == 0) return null;
        var sheet = data.GetSubrowExcelSheet<TreasureSpot>();
        if (sheet.TryGetRow(v.Rank, out var row) && v.SpotSubKey < row.Count)
        {
            var spot = row[v.SpotSubKey];
            if (spot.Location.RowId != 0 && data.GetExcelSheet<Level>().TryGetRow(spot.Location.RowId, out var lv))
                return new MyMapInfo(v.Rank, lv.Territory.RowId, lv.X, lv.Z);
        }
        return new MyMapInfo(v.Rank, 0, float.NaN, float.NaN);
    }

    /// <summary>Opens the game map at a posted link with its flag set (Dalamud's IGameGui; on click only).</summary>
    public bool ShowLink(MapLinkEntry l)
    {
        try { return gameGui.OpenMapWithMapLink(new MapLinkPayload(l.TerritoryId, l.MapId, (int)MathF.Round(l.X * 1000), (int)MathF.Round(l.Z * 1000))); }
        catch (Exception e) { log.Error(e, "Open map failed."); return false; }
    }

    /// <summary>"x 22.5 y 24.6" for a link, from the map's size factor and offsets.</summary>
    public string LinkCoords(MapLinkEntry l)
    {
        if (!data.GetExcelSheet<Map>().TryGetRow(l.MapId, out var m)) return $"{l.X:0} / {l.Z:0}";
        // Dalamud's MapUtil formula: 0.02·offset + 2048/scale + 0.02·value + 1 (scale = SizeFactor).
        float C(float v, short off) => 0.02f * off + 2048f / m.SizeFactor + 0.02f * v + 1f;
        return $"{C(l.X, m.OffsetX):0.0}, {C(l.Z, m.OffsetY):0.0}";
    }

    public string WorldName(uint id) => data.GetExcelSheet<World>().TryGetRow(id, out var w) ? w.Name.ExtractText() : "";

    public string BNpcName(uint id) => id != 0 && data.GetExcelSheet<BNpcName>().TryGetRow(id, out var n) ? n.Singular.ExtractText() : "";

    public string ItemCategory(uint id) => id == 1 ? "Currency"
        : data.GetExcelSheet<Item>().TryGetRow(id, out var i) && i.ItemUICategory.ValueNullable is { } c ? c.Name.ExtractText() : "";

    public string ItemName(uint id) => id == 1 ? "Gil" : data.GetExcelSheet<Item>().TryGetRow(id, out var i) ? i.Name.ExtractText() : $"item {id}";

    /// <summary>Map item → grade, and the treasure dungeons' InstanceContent → ContentFinderCondition, from the client's sheets.</summary>
    private void LoadLookups()
    {
        foreach (var r in data.GetExcelSheet<TreasureHuntRank>())
        {
            if (r.RowId == 0) continue; // row 0 repeats the leather map of row 1
            // The crumble line names the map by item id; which of the two (map item or deciphered key item) is unverified, so both map.
            if (r.ItemName.RowId != 0) rankByItem.TryAdd(r.ItemName.RowId, r.RowId);
            if (r.KeyItemName.RowId != 0) rankByItem.TryAdd(r.KeyItemName.RowId, r.RowId);
        }
        var levels = data.GetExcelSheet<Level>();
        var aes = new List<AetheryteSpot>();
        foreach (var a in data.GetExcelSheet<Aetheryte>())
        {
            if (!a.IsAetheryte || a.Territory.RowId == 0 || a.Level[0].RowId == 0 || !levels.TryGetRow(a.Level[0].RowId, out var lv)) continue;
            var name = a.PlaceName.ValueNullable?.Name.ExtractText() ?? "";
            if (name.Length > 0) aes.Add(new AetheryteSpot(a.RowId, a.Territory.RowId, lv.X, lv.Z, name));
        }
        Aetherytes = aes;
        feeMap = TravelReads.LoadFeeMap(data, log);
        foreach (var c in data.GetExcelSheet<ContentFinderCondition>())
            if (c.ContentLinkType == 1 && TreasureDuties.FromCfc(c.RowId) is not null) cfcByInstance[c.Content.RowId] = c.RowId;
    }

    private SpotIndex BuildSpots()
    {
        var levels = data.GetExcelSheet<Level>();
        var list = new List<DigSpot>();
        foreach (var row in data.GetSubrowExcelSheet<TreasureSpot>())
            foreach (var s in row)
            {
                if (s.Location.RowId == 0 || !levels.TryGetRow(s.Location.RowId, out var lv)) continue;
                list.Add(new DigSpot(s.RowId, lv.Territory.RowId, lv.X, lv.Z, lv.Y));
            }
        return new SpotIndex(list);
    }
}
