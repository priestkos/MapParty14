using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using KosLib;
using MapParty14.Core;

namespace MapParty14;

public sealed partial class MainWindow : Window, IDisposable
{
    private readonly Plugin plugin;
    private KosTheme.Scope? windowTheme;
    private string myMapResult = "";
    private string exportNote = "";
    private string? pendingCopy;
    private bool achievementsOpenOnly;
    private List<SessionEntry> sessions = [];
    private List<MapEntry> maps = [];
    private List<RunEntry> runs = [];
    private List<LootEntry> loot = [];
    private long reloadAt;
    private long trackerVersion = -1;

    public MainWindow(Plugin plugin) : base("MapParty14###MapParty14")
    {
        this.plugin = plugin;
        Size = new Vector2(620, 560);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(460, 360), MaximumSize = new Vector2(1400, 1400) };
    }

    /// <summary>MaterialKos in KosMos colours (decision 9, as StripDeathroll14), pushed before ImGui begins the window.</summary>
    public override void PreDraw()
    {
        windowTheme?.Dispose();
        var frosted = plugin.Config.FrostedWindow;
        AllowBackgroundBlur = !frosted;
        windowTheme = KosTheme.PushWindow(KosAccent.KosMos, material: true, frosted: frosted);
    }

    public override void PostDraw()
    {
        windowTheme?.Dispose();
        windowTheme = null;
    }

    public override void OnClose()
    {
        plugin.WantSnapshot = false;
        plugin.WantAchievements = false;
        plugin.WantRoute = false;
    }

    public override void Draw()
    {
        KosTheme.Frost();
        if (pendingCopy is not null)
        {
            ImGui.SetClipboardText(pendingCopy);
            pendingCopy = null;
        }
        ReloadHistory();

        var probeOpen = false;
        var trackerOpen = false;
        var achievementsOpen = false;
        using (var bar = ImRaii.TabBar("##tabs"))
        {
            if (bar)
            {
                using (var t = ImRaii.TabItem("Tracker")) if (t) { trackerOpen = true; DrawTracker(); }
                using (var t = ImRaii.TabItem("Run")) if (t) DrawRun();
                using (var t = ImRaii.TabItem("Stats")) if (t) DrawStats();
                using (var t = ImRaii.TabItem("History")) if (t) DrawHistory();
                using (var t = ImRaii.TabItem("Achievements")) if (t) { achievementsOpen = true; DrawAchievements(); }
                using (var t = ImRaii.TabItem("Probe")) if (t) { probeOpen = true; DrawProbe(); }
                using (var t = ImRaii.TabItem("Settings")) if (t) DrawSettings();
            }
        }
        plugin.WantSnapshot = probeOpen || (trackerOpen && plugin.Config.CofferPeek);
        plugin.WantAchievements = achievementsOpen;
        plugin.WantRoute = trackerOpen;
    }

    public void Dispose() => windowTheme?.Dispose();

    private void ReloadHistory()
    {
        var now = Environment.TickCount64;
        var v = plugin.Tracker?.Version ?? 0;
        if (plugin.Store is null || (now < reloadAt && v == trackerVersion)) return;
        reloadAt = now + 5000;
        trackerVersion = v;
        sessions = plugin.Store.Sessions();
        maps = plugin.Store.Maps();
        runs = plugin.Store.Runs();
        loot = plugin.Store.Loot();
    }

    // ---- Run ----

    private void DrawRun()
    {
        if (StoreMissing()) return;
        if (!plugin.Config.Tracking)
            Kos.Callout("Automatic tracking is off (Settings). Maps can still be added by hand.", ImGuiColors.DalamudOrange);
        ImGui.Spacing();
        var current = sessions.LastOrDefault(s => s.End is null);
        Kos.Section("Current run", "01");
        if (current is null) Kos.EmptyState("No run in progress.");
        else SummaryCard("current", RunStats.Summarise(maps.Where(m => m.SessionId == current.Id), runs.Where(r => r.SessionId == current.Id), loot.Where(l => l.SessionId == current.Id)));
        ImGui.Spacing();
        Kos.Section("All time", "02");
        if (maps.Count == 0 && runs.Count == 0) Kos.EmptyState("No maps recorded yet.");
        else SummaryCard("alltime", RunStats.Summarise(maps, runs, loot));
    }

    private static void SummaryCard(string id, RunSummary s)
    {
        Kos.Card(id, KosColor.FoxfireGold, () =>
        {
            Kos.KeyValue("Maps opened", s.All.Used.ToString());
            Kos.KeyValue("Portals spawned", s.All.Portals.ToString());
            Kos.KeyValue("Portal rate", s.All.PortalRate.Text);
            Kos.KeyValue("Dungeon runs", s.All.Runs.ToString());
            Kos.KeyValue("Final rooms reached", s.All.FinalRooms.ToString());
            Kos.KeyValue("Final-room rate", s.All.FinalRate.Text);
            Kos.KeyValue("Cleared", s.All.ClearRate.Text);
            Kos.KeyValue("Gil (yours)", s.Gil.ToString("N0"));
        });
        Kos.Card(id + "-thief", KosColor.Crimson, () =>
        {
            ImGui.TextUnformatted("Timeworn Thief's Maps");
            Kos.KeyValue("Deciphered (yours)", s.Thief.Deciphered.ToString());
            Kos.KeyValue("Opened", s.Thief.Used.ToString());
            Kos.KeyValue("Portals", s.Thief.Portals.ToString());
            Kos.KeyValue("Portal rate", s.Thief.PortalRate.Text);
            Kos.KeyValue("Final rooms reached", $"{s.Thief.FinalRooms} of {s.Thief.Runs} runs");
            Kos.KeyValue("Final-room rate", s.Thief.FinalRate.Text);
        });
    }

    // ---- History ----

    private void DrawHistory()
    {
        if (StoreMissing()) return;
        var (ns, nm, nr) = (sessions.Count, maps.Count, runs.Count);
        ImGui.TextUnformatted($"{ns} runs (sessions), {nm} maps, {nr} dungeon runs in {plugin.Store!.Path}");
        ImGui.Spacing();
        if (MaterialKos.Button("Export CSV", MaterialButton.Tonal, FontAwesomeIcon.FileCsv)) ExportCsv();
        ImGui.SameLine();
        if (MaterialKos.Button("Export JSON", MaterialButton.Tonal, FontAwesomeIcon.FileCode)) ExportJson();
        ImGui.SameLine();
        if (MaterialKos.Button("Copy sessions CSV", MaterialButton.Text, FontAwesomeIcon.Copy))
        {
            pendingCopy = Export.SessionsCsv(sessions, maps, runs);
            exportNote = "Sessions CSV copied.";
        }
        if (exportNote.Length > 0) ImGui.TextWrapped(exportNote);
        ImGui.Spacing();
        if (sessions.Count == 0)
        {
            Kos.EmptyState("No runs yet.");
            return;
        }
        ImGui.TextDisabled("Right-click a night: copy its recap (Discord text or a Markdown table) or the loot-value split.");
        using var table = ImRaii.Table("##sessions", 6, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.SizingStretchProp);
        if (!table) return;
        ImGui.TableSetupScrollFreeze(0, 1);
        foreach (var h in new[] { "Started", "Maps", "Portal rate", "Final rooms", "Thief (opened / portals / finals)", "Gil" })
            ImGui.TableSetupColumn(h);
        ImGui.TableHeadersRow();
        foreach (var s in Enumerable.Reverse(sessions))
        {
            var sum = RunStats.Summarise(maps.Where(m => m.SessionId == s.Id), runs.Where(r => r.SessionId == s.Id), loot.Where(l => l.SessionId == s.Id));
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.Selectable(s.Start.ToLocalTime().ToString("yyyy-MM-dd HH:mm") + "##s" + s.Id, false, ImGuiSelectableFlags.SpanAllColumns);
            SessionContextMenu(s);
            ImGui.TableNextColumn(); ImGui.TextUnformatted(sum.All.Used.ToString());
            ImGui.TableNextColumn(); ImGui.TextUnformatted(sum.All.PortalRate.Text);
            ImGui.TableNextColumn(); ImGui.TextUnformatted(sum.All.FinalRate.Text);
            ImGui.TableNextColumn(); ImGui.TextUnformatted($"{sum.Thief.Used} / {sum.Thief.Portals} / {sum.Thief.FinalRooms}");
            ImGui.TableNextColumn(); ImGui.TextUnformatted(sum.Gil.ToString("N0"));
        }
    }

    private void SessionContextMenu(SessionEntry s)
    {
        using var ctx = ImRaii.ContextPopupItem("##sctx" + s.Id);
        if (!ctx || plugin.Store is not { } store) return;
        if (ImGui.MenuItem("Copy recap (text)")) { pendingCopy = Recap.Plain(s, store.LoadAll(), plugin.RankName, plugin.DutyName, PlayerLabel); exportNote = "Recap copied."; }
        if (ImGui.MenuItem("Copy recap (Markdown table)")) { pendingCopy = Recap.Markdown(s, store.LoadAll(), plugin.RankName, plugin.DutyName, PlayerLabel); exportNote = "Recap copied."; }
        if (ImGui.MenuItem("Copy loot-value split"))
        {
            var d = store.LoadAll();
            var members = d.Members.Where(m => m.SessionId == s.Id).Select(m => m.Player);
            var (rows, unpriced) = GilSplit.Compute(d.Loot.Where(l => l.SessionId == s.Id), members, plugin.Prices.Price, plugin.MyName);
            var sb = new System.Text.StringBuilder("Loot value split (items only; gil is shared out by the game)\n");
            foreach (var r in rows) sb.Append($"{PlayerLabel(r.Player)}: items {r.LootValue:N0}, share {r.Share:N0}, {(r.Owes >= 0 ? "owes" : "is owed")} {Math.Abs(r.Owes):N0}\n");
            if (unpriced > 0) sb.Append($"{unpriced} loot lines had no price (turn on market prices and fetch them in Stats > Loot).\n");
            pendingCopy = sb.ToString();
            exportNote = "Split copied.";
        }
    }

    private void ExportCsv()
    {
        try
        {
            var all = plugin.Store!.LoadAll(includeDeleted: true);
            var a = plugin.WriteExport("sessions.csv", Export.SessionsCsv(all.Sessions, all.Maps, all.Runs));
            plugin.WriteExport("maps.csv", Export.MapsCsv(all.Maps, plugin.RankName));
            plugin.WriteExport("runs.csv", Export.RunsCsv(all.Runs));
            plugin.WriteExport("checkpoints.csv", Export.CheckpointsCsv(all.Checkpoints));
            plugin.WriteExport("loot.csv", Export.LootCsv(all.Loot, plugin.ItemName));
            plugin.WriteExport("members.csv", Export.MembersCsv(all.Members));
            exportNote = $"Wrote sessions, maps, runs, checkpoints, loot and members CSV next to {a}";
        }
        catch (Exception e) { exportNote = $"Export failed: {e.Message}"; }
    }

    private void ExportJson()
    {
        try { exportNote = "Wrote " + plugin.WriteExport("history.json", Export.Json(plugin.Store!.LoadAll(includeDeleted: true), DateTimeOffset.UtcNow)); }
        catch (Exception e) { exportNote = $"Export failed: {e.Message}"; }
    }

    // ---- Achievements ----

    private void DrawAchievements()
    {
        plugin.WantAchievements = true;
        var status = plugin.AchievementStatus;
        var loaded = status is not null;
        if (!loaded)
            Kos.Callout("The game has not loaded your achievements this session. Open the Achievements window once (it loads them), then come back. Nothing is requested from the server by MapParty14.", ImGuiColors.DalamudOrange);
        ImGui.Checkbox("Not done only", ref achievementsOpenOnly);
        ImGui.SameLine();
        Kos.HelpMarker("Own count = what MapParty14 has recorded since it was installed, so it starts at 0. The game's own counter includes every map before that.");
        var me = plugin.MyName;
        var done = 0;
        using var table = ImRaii.Table("##ach", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.SizingStretchProp);
        if (!table) return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Achievement", ImGuiTableColumnFlags.WidthStretch, 3);
        ImGui.TableSetupColumn("What", ImGuiTableColumnFlags.WidthStretch, 3);
        ImGui.TableSetupColumn("Own count", ImGuiTableColumnFlags.WidthStretch, 1.4f);
        ImGui.TableSetupColumn("Game", ImGuiTableColumnFlags.WidthStretch, 1.2f);
        ImGui.TableHeadersRow();
        foreach (var row in plugin.Achievements)
        {
            bool? isDone = status is not null && status.TryGetValue(row.Def.Id, out var d) ? d : null;
            if (isDone == true) done++;
            if (achievementsOpenOnly && isDone == true) continue;
            var own = AchievementTable.OwnCount(row.Def, maps, runs, me);
            ImGui.TableNextRow();
            ImGui.TableNextColumn(); ImGui.TextUnformatted(row.Name);
            ImGui.TableNextColumn(); ImGui.TextUnformatted(row.Def.Kind switch
            {
                AchievementKind.Dig => plugin.RankName(row.Def.Arg),
                AchievementKind.Run => "Runs: " + plugin.DutyName(row.Def.Arg),
                _ => "Final room: " + plugin.DutyName(row.Def.Arg),
            });
            ImGui.TableNextColumn(); ImGui.TextUnformatted($"{Math.Min(own, (int)row.Target)} / {row.Target}");
            ImGui.TableNextColumn();
            if (isDone is null) ImGui.TextDisabled("?");
            else if (isDone.Value) ImGui.TextColored(ImGuiColors.HealerGreen, "Done");
            else ImGui.TextUnformatted("Not yet");
        }
        if (loaded) ImGui.TextDisabled($"{done} of {plugin.Achievements.Count} done");
    }

    // ---- Probe ----

    private void DrawProbe()
    {
        var log = plugin.Probe.Log;
        Kos.Section("Recording", "01");
        if (log.Recording)
        {
            Kos.Badge("Recording", ImGuiColors.DalamudRed);
            ImGui.SameLine();
            if (MaterialKos.Button("Stop", MaterialButton.Outlined, FontAwesomeIcon.Stop)) plugin.StopProbe();
            ImGui.TextWrapped(log.FilePath ?? "");
            ImGui.TextUnformatted($"{log.Written} lines written; " + string.Join(", ", log.Counts.OrderBy(k => k.Key).Select(k => $"{k.Key} {k.Value}")));
        }
        else
        {
            if (MaterialKos.Button("Start recording", MaterialButton.Filled, FontAwesomeIcon.Circle)) plugin.StartProbe();
            ImGui.SameLine();
            Kos.HelpMarker("Writes game log messages (ids, parameters, who), system chat lines, chat lines carrying a map link, inventory changes and duty events to a local JSONL file in the plugin's config folder. Listen-only: nothing is changed or sent. The file holds player names from those lines and stays on this PC.");
        }

        ImGui.Spacing();
        Kos.Section("Live", "02");
        var s = plugin.Snapshot;
        if (s is null) Kos.EmptyState("Reading...");
        else
        {
            Kos.KeyValue("Zone", $"{plugin.TerritoryName(s.TerritoryId)} ({s.TerritoryId})");
            Kos.KeyValue("Duty (CFC)", s.ContentFinderConditionId == 0 ? "none" : $"{plugin.DutyName(s.ContentFinderConditionId)} ({s.ContentFinderConditionId})");
            Kos.KeyValue("Treasure dungeon", s.Duty is { } d ? $"yes, {d.Shape}, {d.Stages} stages" : "no");
            Kos.KeyValue("Instance director", s.DirectorType ?? "none");
            Kos.KeyValue("Coffers in range", s.Coffers.Count.ToString());
            foreach (var c in s.Coffers)
                ImGui.TextWrapped($"  {c.Name} [{c.Kind}, {c.State}] {c.Distance:0.0} y, items: {(c.LootableItemIds.Length == 0 ? "none" : string.Join(", ", c.LootableItemIds))}");
        }
        if (MaterialKos.Button("Read my map", MaterialButton.Tonal, FontAwesomeIcon.Map)) myMapResult = plugin.ReadMyMap();
        ImGui.SameLine();
        Kos.HelpMarker("Asks the game which map you have deciphered (EventItemManager). Press it with and without a deciphered map: the probe file records both answers.");
        if (myMapResult.Length > 0) ImGui.TextWrapped(myMapResult);

        ImGui.Spacing();
        Kos.Section("Dig spots", "03");
        var idx = plugin.Spots;
        ImGui.TextWrapped($"{idx.Count} dig spots from the client's TreasureSpot sheet; {idx.SharedSpots()} lie within 5 units of another map grade's spot, so a grade guessed from where a map was dug can have more than one candidate.");
        if (s?.Position is { } pos)
        {
            var near = idx.Candidates(s.TerritoryId, pos.X, pos.Z, 10f);
            ImGui.TextWrapped(near.Count == 0 ? "No dig spot within 10 units of you." : "Near you: " + string.Join(", ", near.Select(c => $"{plugin.RankName(c.Rank)} {c.Distance:0.0} y")));
        }

        if (log.Recording)
        {
            ImGui.Spacing();
            Kos.Section("Last lines", "04");
            using var child = ImRaii.Child("##recent", new Vector2(0, 160), true);
            foreach (var l in log.Recent.Reverse()) ImGui.TextWrapped(l);
        }
    }

    // ---- Settings ----

    private void DrawSettings()
    {
        Kos.Section("Tracking", "01");
        var cfg = plugin.Config;
        var changed = false;
        var tracking = cfg.Tracking;
        if (MaterialKos.Switch("Record maps, runs and loot automatically", ref tracking)) { cfg.Tracking = tracking; changed = true; }
        var idle = cfg.SessionIdleHours;
        ImGui.SetNextItemWidth(160 * ImGui.GetIO().FontGlobalScale);
        if (ImGui.SliderFloat("End the map night after this many hours without a map", ref idle, 0.5f, 24f, "%.1f h")) { cfg.SessionIdleHours = idle; changed = true; }
        var party = cfg.LinksFromPartyOnly;
        if (MaterialKos.Switch("Only take map links from party members", ref party)) { cfg.LinksFromPartyOnly = party; changed = true; }
        var keep = cfg.DontOverwriteLinks;
        if (MaterialKos.Switch("Keep a player's first link until it is cleared", ref keep)) { cfg.DontOverwriteLinks = keep; changed = true; }
        var clearDug = cfg.ClearLinkWhenDug;
        if (MaterialKos.Switch("Clear a player's link once their map is recorded", ref clearDug)) { cfg.ClearLinkWhenDug = clearDug; changed = true; }
        var hz = cfg.HighlightZone;
        if (MaterialKos.Switch("Highlight links in your zone", ref hz)) { cfg.HighlightZone = hz; changed = true; }
        var hc = cfg.HighlightClosest;
        if (MaterialKos.Switch("Highlight the link closest to you", ref hc)) { cfg.HighlightClosest = hc; changed = true; }
        var dbl = cfg.DoubleClickToEnd;
        if (MaterialKos.Switch("\"End map night\" needs a second click", ref dbl)) { cfg.DoubleClickToEnd = dbl; changed = true; }
        var mode = (int)cfg.ZoneTable;
        ImGui.TextUnformatted("Map links by zone:");
        ImGui.SameLine();
        if (Kos.Segmented("##zonemode", ref mode, "In the window", "Own window", "Hidden")) { cfg.ZoneTable = (ZoneTableMode)mode; changed = true; }
        var hideEmpty = cfg.HideZoneTableWhenEmpty;
        if (MaterialKos.Switch("Hide the zone table when no links are posted", ref hideEmpty)) { cfg.HideZoneTableWhenEmpty = hideEmpty; changed = true; }
        ImGui.TextUnformatted("Map links count from:");
        foreach (var ch in MapParty14.Game.TrackerHost.LinkChannelChoices)
        {
            var on = cfg.LinkChannels.Contains(ch);
            ImGui.SameLine();
            if (ImGui.Checkbox(ch.ToString() + "##ch" + (int)ch, ref on))
            {
                cfg.LinkChannels = on ? [.. cfg.LinkChannels, ch] : cfg.LinkChannels.Where(c => c != ch).ToArray();
                changed = true;
            }
        }
        ImGui.Spacing();
        Kos.Section("Party chat, notices, prices", "02");
        var chat = cfg.AllowPartyChat;
        if (MaterialKos.Switch("Party chat buttons (announce a link, post my map)", ref chat)) { cfg.AllowPartyChat = chat; changed = true; }
        ImGui.SameLine();
        Kos.HelpMarker("Off by default. When on, MapParty14 posts only when you press Announce (right-click a player) or Post my map, to party chat, one line at a time and 2 s apart. The game's sanitiser must leave the line unchanged or it is not sent. <flag> is expanded by the game; <name>, <firstname>, <fullname> by MapParty14.");
        if (cfg.AllowPartyChat)
        {
            var ann = cfg.AnnounceTemplate;
            ImGui.SetNextItemWidth(260 * ImGui.GetIO().FontGlobalScale);
            if (ImGui.InputText("Announce message", ref ann, 120)) { cfg.AnnounceTemplate = ann; changed = true; }
            ImGui.SameLine();
            ImGui.TextDisabled("e.g. " + ChatLines.Fill(cfg.AnnounceTemplate, ChatLines.DefaultAnnounce, plugin.Tracker?.Me));
            var mm = cfg.MyMapTemplate;
            ImGui.SetNextItemWidth(260 * ImGui.GetIO().FontGlobalScale);
            if (ImGui.InputText("My map message", ref mm, 120)) { cfg.MyMapTemplate = mm; changed = true; }
        }
        var toast = cfg.ToastLinkInZone;
        if (MaterialKos.Switch("Toast when a party member posts a map link in your zone", ref toast)) { cfg.ToastLinkInZone = toast; changed = true; }
        var echo = cfg.EchoLinkInZone;
        if (MaterialKos.Switch("...and an Echo line in your chat log (local only)", ref echo)) { cfg.EchoLinkInZone = echo; changed = true; }
        var strip = cfg.DutyStrip;
        if (MaterialKos.Switch("Run strip inside treasure dungeons", ref strip)) { cfg.DutyStrip = strip; changed = true; }
        var peek = cfg.CofferPeek;
        if (MaterialKos.Switch("Show what a coffer near you holds (when the game has filled it in)", ref peek)) { cfg.CofferPeek = peek; changed = true; }
        var market = cfg.MarketPrices;
        if (MaterialKos.Switch("Market prices from Universalis (loot value)", ref market)) { cfg.MarketPrices = market; changed = true; }
        ImGui.SameLine();
        Kos.HelpMarker("Off by default. When on, the Stats loot view gets a Fetch prices button: it asks universalis.app for the items in view, for your home data centre, and keeps the answer 90 minutes. Nothing is sent anywhere else.");
        if (changed) { cfg.Normalize(); plugin.SaveConfig(); plugin.ApplyTrackerSettings(); }

        ImGui.Spacing();
        Kos.Section("Window and probe", "03");
        var frosted = plugin.Config.FrostedWindow;
        if (MaterialKos.Switch("Frosted window", ref frosted)) { plugin.Config.FrostedWindow = frosted; plugin.SaveConfig(); }
        var onLoad = plugin.Config.ProbeOnLoad;
        if (MaterialKos.Switch("Start the probe recording when the plugin loads", ref onLoad)) { plugin.Config.ProbeOnLoad = onLoad; plugin.SaveConfig(); }
        ImGui.Spacing();
        ImGui.TextDisabled("Market prices (Universalis) arrive with the loot view; they will be off by default.");
        if (plugin.Store is { } st) ImGui.TextDisabled($"History database: {st.Path} (schema {st.UserVersion})");
    }

    private bool StoreMissing()
    {
        if (plugin.Store is not null) return false;
        Kos.Callout($"The history database could not be opened: {plugin.StoreError}", ImGuiColors.DalamudRed);
        return true;
    }
}
