using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Utility.Raii;
using KosLib;
using MapParty14.Core;

namespace MapParty14;

/// <summary>The Tracker tab: tonight's party, their links and maps, the run in progress (Map Party Assist F1-F11).</summary>
public sealed partial class MainWindow
{
    private long endClickAt;

    private void DrawTracker()
    {
        if (StoreMissing() || plugin.Tracker is not { } tr) return;
        if (!plugin.Config.Tracking)
            Kos.Callout("Automatic tracking is off (Settings). Maps can still be added by hand.", ImGuiColors.DalamudOrange);

        DrawSessionBar(tr);
        if (tr.Run is { Duty: { } duty } run) DrawRunStrip(tr, run, duty);
        ImGui.Spacing();
        Kos.Section("Party", "01");
        DrawPartyTable(tr);
        if (plugin.Config.ZoneTable == ZoneTableMode.Docked) DrawZoneTable(tr, docked: true);
        DrawCofferPeek();
        ImGui.Spacing();
        Kos.Section("Maps tonight", "02");
        DrawSessionMaps(tr);
        ImGui.Spacing();
        Kos.Section("Route", "03");
        DrawRoute(tr);
    }

    private void DrawSessionBar(Tracker tr)
    {
        var s = tr.Session;
        if (s is null)
        {
            ImGui.TextUnformatted("No map night running. It starts on its own with the first coffer or dungeon.");
            if (MaterialKos.Button("Start map night", MaterialButton.Tonal, FontAwesomeIcon.Play)) tr.StartSession(DateTimeOffset.UtcNow);
        }
        else
        {
            var maps = tr.SessionMaps;
            ImGui.TextUnformatted($"Map night since {s.Start.ToLocalTime():HH:mm}: {maps.Count} maps, {maps.Count(m => m.Portal)} portals.");
            var label = plugin.Config.DoubleClickToEnd && Environment.TickCount64 - endClickAt < 1500 ? "Click again to end" : "End map night";
            if (MaterialKos.Button(label, MaterialButton.Outlined, FontAwesomeIcon.Stop))
            {
                if (!plugin.Config.DoubleClickToEnd || Environment.TickCount64 - endClickAt < 1500) { tr.EndSession(DateTimeOffset.UtcNow); endClickAt = 0; }
                else endClickAt = Environment.TickCount64;
            }
            ImGui.SameLine();
            Kos.HelpMarker($"Ends tonight's run: its maps leave this tab and stay in History. It also ends on its own after {plugin.Config.SessionIdleHours:0.#} h without a map.");
        }
        ImGui.SameLine();
        if (MaterialKos.Button("Add map", MaterialButton.Text, FontAwesomeIcon.Plus)) ImGui.OpenPopup("##addmap");
        if (plugin.Config.AllowPartyChat)
        {
            ImGui.SameLine();
            if (MaterialKos.Button("Post my map", MaterialButton.Text, FontAwesomeIcon.MapMarkerAlt)) plugin.PostMyMap();
            if (ImGui.IsItemHovered()) ImGui.SetTooltip($"Sets the flag at your deciphered map and posts \"{plugin.Config.MyMapTemplate}\" to party chat.");
        }
        using (var pop = ImRaii.Popup("##addmap"))
        {
            if (pop)
            {
                ImGui.TextUnformatted("Add a map by hand for:");
                foreach (var p in Everyone(tr))
                    if (ImGui.Selectable(PlayerLabel(p) + "##add" + p)) tr.AddManualMap(DateTimeOffset.UtcNow, p, plugin.CurrentTerritory);
                if (ImGui.Selectable("Owner unknown##addnone")) tr.AddManualMap(DateTimeOffset.UtcNow, null, plugin.CurrentTerritory);
            }
        }
        if (tr.Status.Length > 0) ImGui.TextDisabled(tr.Status);
        if (plugin.ChatNote.Length > 0) ImGui.TextDisabled(plugin.ChatNote);
    }

    private void DrawRunStrip(Tracker tr, RunEntry run, TreasureDuty duty)
    {
        Kos.Card("run-strip", KosColor.FoxfireGold, () =>
        {
            ImGui.TextUnformatted(plugin.DutyName(duty.ContentFinderConditionId));
            ImGui.SameLine();
            Kos.Pips(tr.Stage.Stage, duty.Stages, KosColor.FoxfireGold);
            ImGui.SameLine();
            ImGui.TextUnformatted($"stage {tr.Stage.Stage} of {duty.Stages}{(tr.Stage.Cleared ? ", cleared" : tr.Stage.Failed ? ", over" : "")}");
            if (tr.LastCheckpoint is { Kind: CheckpointKind.Summon } c)
                ImGui.TextDisabled($"Last summon: {TierLabel(c.Tier)} {plugin.BNpcName(c.BNpcName)}{(c.Saved ? " (saved)" : "")}");
            if (run.MapId is null) ImGui.TextDisabled("No map matched to this run (entered more than 10 min after the last coffer).");
            else if (run.Owner is { } o) ImGui.TextDisabled($"Map of {PlayerLabel(o)}");
        });
    }

    // ---- party ----

    private void DrawPartyTable(Tracker tr)
    {
        var maps = tr.SessionMaps;
        var rows = Everyone(tr).ToList();
        var recent = tr.RecentMembers.Where(r => !rows.Any(x => Players.Same(x, r))).ToList();
        var (terr, pos) = (plugin.CurrentTerritory, plugin.MyPosition);
        var closest = pos is { } p0 && plugin.Config.HighlightClosest ? tr.Links.Closest(terr, p0.X, p0.Z) : null;

        using var table = ImRaii.Table("##party", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp);
        if (!table) return;
        ImGui.TableSetupColumn("Player", ImGuiTableColumnFlags.WidthStretch, 3);
        ImGui.TableSetupColumn("Maps", ImGuiTableColumnFlags.WidthStretch, 1);
        ImGui.TableSetupColumn("Portals", ImGuiTableColumnFlags.WidthStretch, 1);
        ImGui.TableSetupColumn("Map link", ImGuiTableColumnFlags.WidthStretch, 3);
        ImGui.TableHeadersRow();
        foreach (var p in rows) PartyRow(tr, p, maps, terr, closest, left: false);
        foreach (var p in recent) PartyRow(tr, p, maps, terr, closest, left: true);
        var unknown = maps.Where(m => m.Owner is null).ToList();
        if (unknown.Count > 0)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn(); ImGui.TextColored(ImGuiColors.DalamudOrange, "Owner unknown");
            ImGui.TableNextColumn(); ImGui.TextUnformatted(unknown.Count.ToString());
            ImGui.TableNextColumn(); ImGui.TextUnformatted(unknown.Count(m => m.Portal).ToString());
            ImGui.TableNextColumn(); ImGui.TextDisabled("right-click a map below to give it to someone");
        }
    }

    private void PartyRow(Tracker tr, string player, IReadOnlyList<MapEntry> maps, uint terr, MapLinkEntry? closest, bool left)
    {
        var own = maps.Where(m => Players.Same(m.Owner, player)).ToList();
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        using (ImRaii.PushColor(ImGuiCol.Text, ImGui.GetColorU32(ImGuiCol.TextDisabled), left))
            ImGui.TextUnformatted(PlayerLabel(player) + (left ? " (left)" : ""));
        if (ImGui.IsItemHovered() && own.Any(m => m.OwnerInferred)) ImGui.SetTooltip("Some of these maps were matched by where the coffer was dug (nearest posted link): inferred.");
        ImGui.TableNextColumn(); ImGui.TextUnformatted(own.Count.ToString() + (own.Any(m => m.OwnerInferred) ? "*" : ""));
        ImGui.TableNextColumn(); ImGui.TextUnformatted(own.Count(m => m.Portal).ToString());
        ImGui.TableNextColumn();
        var link = tr.Links.Of(player) ?? tr.Links.Snapshot.FirstOrDefault(l => Players.Same(l.Player, player));
        if (link is null)
        {
            ImGui.TextDisabled("–");
        }
        else
        {
            Vector4? col = closest is not null && closest.Id == link.Id ? ImGuiColors.DalamudOrange
                : plugin.Config.HighlightZone && link.TerritoryId == terr ? ImGuiColors.DalamudYellow : null;
            using (ImRaii.PushColor(ImGuiCol.Text, col ?? Vector4.Zero, col is not null))
                if (ImGui.Selectable($"{plugin.TerritoryName(link.TerritoryId)} ({plugin.LinkCoords(link)})##link{player}"))
                    plugin.ShowLink(link);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Click: open the map with this flag. Right-click: clear or restore.");
        }
        using var ctx = ImRaii.ContextPopupItem("##pctx" + player);
        if (!ctx) return;
        if (link is not null && ImGui.MenuItem("Flag only")) plugin.FlagLink(link);
        if (link is not null && plugin.Config.AllowPartyChat && ImGui.MenuItem("Announce map link to party chat")) plugin.AnnounceLink(link);
        if (link is not null && ImGui.MenuItem("Clear map link")) tr.ClearLink(link.Player);
        if (tr.Links.CanRestore(player) && ImGui.MenuItem("Restore last map link")) tr.RestoreLink(player);
        if (ImGui.MenuItem("Add a map for this player")) tr.AddManualMap(DateTimeOffset.UtcNow, player, plugin.CurrentTerritory);
    }

    private void DrawZoneTable(Tracker tr, bool docked)
    {
        var zones = tr.Links.ByZone();
        if (zones.Count == 0 && plugin.Config.HideZoneTableWhenEmpty) return;
        if (docked) { ImGui.Spacing(); ImGui.TextDisabled("Map links by zone"); }
        if (zones.Count == 0) { Kos.EmptyState("No links posted."); return; }
        using var table = ImRaii.Table("##zones" + docked, 3, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp);
        if (!table) return;
        ImGui.TableSetupColumn("Zone", ImGuiTableColumnFlags.WidthStretch, 3);
        ImGui.TableSetupColumn("Links", ImGuiTableColumnFlags.WidthStretch, 1);
        ImGui.TableSetupColumn("Who", ImGuiTableColumnFlags.WidthStretch, 4);
        ImGui.TableHeadersRow();
        var terr = plugin.CurrentTerritory;
        foreach (var (zone, links) in zones)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            if (zone == terr && plugin.Config.HighlightZone) ImGui.TextColored(ImGuiColors.DalamudYellow, plugin.TerritoryName(zone));
            else ImGui.TextUnformatted(plugin.TerritoryName(zone));
            ImGui.TableNextColumn(); ImGui.TextUnformatted(links.Count.ToString());
            ImGui.TableNextColumn(); ImGui.TextUnformatted(string.Join(", ", links.Select(l => Players.Name(l.Player))));
        }
    }

    /// <summary>The undocked "Map links by zone" window's body.</summary>
    public void DrawZoneWindowBody()
    {
        if (plugin.Tracker is { } tr) DrawZoneTable(tr, docked: false);
    }

    // ---- coffer peek (N10) and route (N4) ----

    private void DrawCofferPeek()
    {
        if (!plugin.Config.CofferPeek || plugin.Snapshot is not { } s) return;
        foreach (var c in s.Coffers.Where(c => c.Distance <= 15 && c.LootableItemIds.Length > 0))
            ImGui.TextColored(ImGuiColors.ParsedGold, $"{c.Name} holds: " + string.Join(", ", c.LootableItemIds.Where(i => i != 0).Select(plugin.ItemName)));
    }

    private void DrawRoute(Tracker tr)
    {
        var links = tr.Links.Snapshot;
        if (links.Count == 0) { Kos.EmptyState("No links posted."); return; }
        var goal = (int)plugin.Config.RouteGoal;
        if (Kos.Segmented("##goal", ref goal, "Fastest", "Least gil"))
        {
            plugin.Config.RouteGoal = (RouteGoal)goal;
            plugin.SaveConfig();
        }
        ImGui.SameLine();
        Kos.HelpMarker("Every order of the posted links is compared (up to 12 links; more than that, each step takes the cheapest next leg). "
            + "Each leg is the better of flying on from where you are or teleporting to any attuned aetheryte in that zone, a closer one in your own zone included. "
            + "A leg costs its fare from the zone you leave, the 5 s cast, your loading screen, and the straight line from the aetheryte at your speed. "
            + "Walls, cliffs and water make a ground route longer than the straight line. Teleport goes only when you press it.");
        var previews = plugin.Config.UseRoutePreviews;
        if (ImGui.Checkbox("MappingTheRealm previews", ref previews))
        {
            plugin.Config.UseRoutePreviews = previews;
            plugin.SaveConfig();
        }
        if (previews)
        {
            ImGui.SameLine();
            Kos.HelpMarker("Read-only. Simulated legs start at your position. Mesh distances use your current zone. Other legs use standalone estimates. No automatic travel.");
            ImGui.TextUnformatted(plugin.Navigation.Status);
        }
        var route = CurrentRoute(links);
        var pace = plugin.Pace;
        var check = plugin.Teleports.Check;
        ImGui.TextDisabled(
            (plugin.Teleports.AttunedKnown
                ? check.Exact ? $"Fares: exact (the fee formula matched all {check.Checked} prices in your Teleport window)."
                : plugin.FeeSheets.IsEmpty ? "Fares: exact from this zone only (the fee sheets could not be read)."
                : check.Mismatches > 0 ? $"Fares from other zones are estimates (the fee formula missed {check.Mismatches} of {check.Checked} prices in your Teleport window)."
                : "Fares from other zones are estimates (your Teleport window has no full-price entry to check the fee formula against)."
                : "Fares: reading your Teleport window...")
            + $"  Speed: {pace.YalmsPerSecond:0.0} y/s" + (pace.SpeedMeasured ? ", measured while mounted." : " (running; ride for half a minute to measure yours).")
            + (pace.LoadMeasured ? $"  Loading screen: {pace.LoadSeconds:0.0} s, measured." : "  Loading screens: not measured yet, counted as 0 s."));
        var gil = route.GilKnown ? $"{(route.GilExact ? "" : "~")}{route.Gil:N0} gil" : $"at least {route.Gil:N0} gil";
        var omitted = route.Stops.Count(s => !s.Reachable);
        if (omitted > 0) ImGui.TextColored(ImGuiColors.DalamudOrange, $"Excluded from totals: {omitted} stops without a known route.");
        ImGui.TextUnformatted($"About {TimeText(route.Seconds)}, {gil}, {route.Teleports} teleport{(route.Teleports == 1 ? "" : "s")}"
            + (route.Optimal ? " (best order for these estimates)." : " (cheapest next step; too many links to compare every order)."));

        using var table = ImRaii.Table("##route", 5, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp);
        if (!table) return;
        ImGui.TableSetupColumn("#", ImGuiTableColumnFlags.WidthFixed, 22 * ImGui.GetIO().FontGlobalScale);
        ImGui.TableSetupColumn("Link", ImGuiTableColumnFlags.WidthStretch, 4);
        ImGui.TableSetupColumn("How", ImGuiTableColumnFlags.WidthStretch, 4);
        ImGui.TableSetupColumn("Time", ImGuiTableColumnFlags.WidthStretch, 1.2f);
        ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthStretch, 1.6f);
        ImGui.TableHeadersRow();
        var n = 0;
        foreach (var stop in route.Stops)
        {
            n++;
            ImGui.TableNextRow();
            ImGui.TableNextColumn(); ImGui.TextUnformatted(n.ToString());
            ImGui.TableNextColumn();
            if (ImGui.Selectable($"{Players.Name(stop.Link.Player)}: {plugin.TerritoryName(stop.Link.TerritoryId)} ({plugin.LinkCoords(stop.Link)})##r{n}"))
                plugin.ShowLink(stop.Link);
            ImGui.TableNextColumn();
            if (!stop.Reachable)
                ImGui.TextColored(ImGuiColors.DalamudOrange, "no attuned aetheryte in this zone");
            else if (stop.Simulation is { } sim)
            {
                var via = stop.Teleport is { } dest ? $" via {dest.Name}" : "";
                ImGui.TextWrapped($"Simulated: {sim.Modes}{via} (~{sim.Gil:N0} gil)");
            }
            else if (stop.Source == "Mesh")
                ImGui.TextUnformatted($"Mesh: {stop.Yalms:0} y");
            else if (stop.Teleport is { } a)
                ImGui.TextUnformatted($"teleport to {a.Name} ({(stop.Fare is { } f ? $"{(stop.FareExact ? "" : "~")}{f:N0} gil" : "fare unknown")}), then {stop.Yalms:0} y");
            else
                ImGui.TextUnformatted(n == 1 ? $"fly or ride {stop.Yalms:0} y from here" : $"fly or ride {stop.Yalms:0} y on");
            ImGui.TableNextColumn(); ImGui.TextUnformatted(stop.Reachable ? TimeText(stop.Seconds) : "–");
            ImGui.TableNextColumn();
            if (stop.Teleport is { } ae && MaterialKos.Button($"Teleport##t{n}:{ae.Id}:{stop.Link.Player}:{stop.Link.X}:{stop.Link.Z}", MaterialButton.Tonal, FontAwesomeIcon.None))
            {
                plugin.FlagLink(stop.Link);
                plugin.TeleportTo(ae.Id);
            }
        }
    }

    private string routeKey = "";
    private RoutePlan routeCache = RoutePlan.Empty;

    /// <summary>The route, recomputed only when the links, your zone, your position (to 10 y), prices, pace or goal change.</summary>
    private RoutePlan CurrentRoute(IReadOnlyList<MapLinkEntry> links)
    {
        var pos = plugin.MyPosition;
        var batch = plugin.Config.UseRoutePreviews ? plugin.Navigation.Batch : null;
        var key = string.Join(",", links.Select(l => $"{l.Id}:{l.Player}:{l.TerritoryId}:{l.MapId}:{l.X:R}:{l.Z:R}"))
                  + $"|{plugin.CurrentTerritory}|{(pos is { } p ? $"{MathF.Round(p.X / 10)}:{MathF.Round(p.Z / 10)}" : "-")}|{plugin.TravelVersion}|{plugin.Config.RouteGoal}|{batch?.Revision}";
        if (key == routeKey) return routeCache;
        routeCache = RoutePlanner.Plan(links, plugin.Aetherytes, plugin.CurrentTerritory, pos?.X, pos?.Z, plugin.Teleports, plugin.Pace, plugin.Config.RouteGoal, batch?.Hints);
        routeKey = key;
        return routeCache;
    }

    private static string TimeText(int seconds) =>
        seconds < 60 ? $"{seconds} s" : seconds < 3600 ? $"{(int)Math.Round(seconds / 60.0)} min" : $"{seconds / 3600} h {seconds % 3600 / 60:00} min";

    // ---- maps ----

    private void DrawSessionMaps(Tracker tr)
    {
        var maps = tr.SessionMaps;
        if (maps.Count == 0) { Kos.EmptyState("No maps yet tonight."); return; }
        if (MaterialKos.Button("Delete last", MaterialButton.Text, FontAwesomeIcon.Undo) && tr.NewestMap is { } last) tr.Delete(last);
        ImGui.SameLine();
        Kos.HelpMarker("Right-click a map to give it to someone else, set its grade, mark or unmark its portal, or delete it. * = matched by where the coffer was dug, not named by the game. A grade with ~ was read from the dig spot; \"A / B\" means the spot belongs to both grades.");
        using var table = ImRaii.Table("##smaps", 5, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.ScrollY, new Vector2(0, 220 * ImGui.GetIO().FontGlobalScale));
        if (!table) return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Time", ImGuiTableColumnFlags.WidthStretch, 1);
        ImGui.TableSetupColumn("Owner", ImGuiTableColumnFlags.WidthStretch, 2.5f);
        ImGui.TableSetupColumn("Map", ImGuiTableColumnFlags.WidthStretch, 3);
        ImGui.TableSetupColumn("Zone", ImGuiTableColumnFlags.WidthStretch, 2);
        ImGui.TableSetupColumn("Portal", ImGuiTableColumnFlags.WidthStretch, 2.5f);
        ImGui.TableHeadersRow();
        foreach (var m in Enumerable.Reverse(maps))
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.Selectable($"{m.Time.ToLocalTime():HH:mm}##m{m.Id}", false, ImGuiSelectableFlags.SpanAllColumns);
            MapContextMenu(tr, m);
            ImGui.TableNextColumn();
            if (m.Owner is null) ImGui.TextColored(ImGuiColors.DalamudOrange, "unknown");
            else ImGui.TextUnformatted(PlayerLabel(m.Owner) + (m.OwnerInferred ? " *" : ""));
            ImGui.TableNextColumn(); ImGui.TextUnformatted(MapLabel(m));
            ImGui.TableNextColumn(); ImGui.TextUnformatted(plugin.TerritoryName(m.TerritoryId));
            ImGui.TableNextColumn();
            if (m.Portal) ImGui.TextColored(ImGuiColors.HealerGreen, m.DutyCfc is { } c ? plugin.DutyName(c) : "portal");
            else ImGui.TextDisabled("–");
        }
    }

    private void MapContextMenu(Tracker tr, MapEntry m)
    {
        using var ctx = ImRaii.ContextPopupItem("##mctx" + m.Id);
        if (!ctx) return;
        using (var give = ImRaii.Menu("Give to"))
        {
            if (give)
            {
                foreach (var p in Everyone(tr).Concat(tr.RecentMembers).Distinct())
                    if (ImGui.MenuItem(PlayerLabel(p), "", Players.Same(m.Owner, p) && !m.OwnerInferred)) tr.Reassign(m, p);
                if (ImGui.MenuItem("Owner unknown", "", m.Owner is null)) tr.Reassign(m, null);
            }
        }
        using (var grade = ImRaii.Menu("Grade"))
        {
            if (grade)
            {
                foreach (var r in m.Candidates)
                    if (ImGui.MenuItem(plugin.RankName(r), "", m.Rank == r && !m.RankInferred)) tr.SetRank(m, r);
                if (ImGui.MenuItem("Unknown", "", m.Rank is null)) tr.SetRank(m, null);
            }
        }
        if (ImGui.MenuItem(m.Portal ? "Unmark portal" : "Mark as portal")) tr.SetPortal(m, !m.Portal);
        if (ImGui.MenuItem("Delete")) tr.Delete(m);
    }

    // ---- labels ----

    private IEnumerable<string> Everyone(Tracker tr)
    {
        var list = new List<string>();
        if (tr.Me is { } me) list.Add(me);
        foreach (var p in tr.Members) if (!list.Any(x => Players.Same(x, p))) list.Add(p);
        return list;
    }

    /// <summary>"First Last" with the world after it when it is not your own.</summary>
    private string PlayerLabel(string key)
    {
        var me = plugin.Tracker?.Me;
        var w = Players.World(key);
        return w.Length == 0 || (me is not null && Players.World(me) == w) ? Players.Name(key) : $"{Players.Name(key)} ({w})";
    }

    private string MapLabel(MapEntry m)
    {
        if (m.Rank is null) return m.Manual ? "added by hand" : "grade unknown";
        if (m.RankAmbiguous) return string.Join(" / ", m.Candidates.Select(plugin.RankName)) + " ?";
        return plugin.RankName(m.Rank.Value) + (m.RankInferred ? " ~" : "");
    }

    private static string TierLabel(SummonTier t) => t switch
    {
        SummonTier.Lesser => "lesser",
        SummonTier.Greater => "greater",
        SummonTier.Elder => "elder",
        SummonTier.Final => "final",
        SummonTier.Abomination => "abomination",
        SummonTier.Shift => "circles shift:",
        SummonTier.Failed => "failed:",
        _ => "",
    };
}
