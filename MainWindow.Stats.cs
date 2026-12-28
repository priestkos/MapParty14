using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Utility.Raii;
using KosLib;
using MapParty14.Core;
using MapParty14.Game;

namespace MapParty14;

/// <summary>The Stats tab (Map Party Assist's stats window, F12-F18): filters, duty progress, loot, maps, runs, data quality.</summary>
public sealed partial class MainWindow
{
    private int statsRange;          // 0 all time, 1 last 30 days, 2 last 7 days, 3 today
    private int statsDuty = -1;      // index into TreasureDuties.All, -1 all
    private uint statsZone;          // 0 all
    private string statsOwner = "";  // "" anyone
    private string statsMember = "";
    private bool statsSolo, statsCleared, statsLoot, statsDeleted, statsMineChar, statsMineLoot;
    private bool showSequence = true, showWipes = true, omitEmpty;
    private int mapsPage, runsPage;
    private readonly SnapshotCache<StatsKey, StatsSnapshot> statsCache;
    private readonly record struct StatsKey(long Version, int Range, int Duty, uint Zone, string Owner, string Member,
        bool Solo, bool Cleared, bool Loot, bool Deleted, bool MineChar, string? Character);

    private void DrawStats()
    {
        if (StoreMissing()) return;
        var key = new StatsKey(plugin.Tracker?.Version ?? 0, statsRange, statsDuty, statsZone, statsOwner, statsMember,
            statsSolo, statsCleared, statsLoot, statsDeleted, statsMineChar, statsMineChar ? plugin.MyName : null);
        var snapshot = statsCache.Get(key, Environment.TickCount64);
        DrawFilters(snapshot.AllMaps);
        ImGui.Spacing();
        using var bar = ImRaii.TabBar("##stats");
        if (!bar) return;
        using (var t = ImRaii.TabItem("Duty progress")) if (t) DrawDutyProgress(snapshot.Data);
        using (var t = ImRaii.TabItem("Loot")) if (t) DrawLoot(snapshot.Data);
        using (var t = ImRaii.TabItem("Maps")) if (t) DrawMapList(snapshot.Maps);
        using (var t = ImRaii.TabItem("Runs")) if (t) DrawRunList(snapshot.Runs);
        using (var t = ImRaii.TabItem("Data quality")) if (t) DrawQuality(snapshot.Data);
    }

    private StatsFilter BuildFilter()
    {
        var now = DateTimeOffset.Now;
        DateTimeOffset? from = statsRange switch
        {
            1 => now.AddDays(-30),
            2 => now.AddDays(-7),
            3 => new DateTimeOffset(now.Date, now.Offset),
            _ => null,
        };
        return new StatsFilter
        {
            From = from,
            Duties = statsDuty >= 0 ? new HashSet<uint> { TreasureDuties.All[statsDuty].ContentFinderConditionId } : null,
            Zones = statsZone != 0 ? new HashSet<uint> { statsZone } : null,
            Owner = statsOwner.Length > 0 ? statsOwner : null,
            WithMembers = statsMember.Trim().Length > 0 ? [statsMember.Trim()] : null,
            SoloOnly = statsSolo,
            ClearedOnly = statsCleared,
            MustHaveLoot = statsLoot,
            IncludeDeleted = statsDeleted,
            Character = statsMineChar ? plugin.MyName : null,
            IncludeUnknownCharacter = !statsMineChar,
        };
    }

    private StatsSnapshot LoadStats() => new(plugin.Store!.LoadAll(includeDeleted: true), BuildFilter());

    private void DrawFilters(IReadOnlyList<MapEntry> all)
    {
        Kos.Segmented("##range", ref statsRange, "All time", "30 days", "7 days", "Today");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(200 * ImGui.GetIO().FontGlobalScale);
        using (var c = ImRaii.Combo("##duty", statsDuty < 0 ? "Every duty" : plugin.DutyName(TreasureDuties.All[statsDuty].ContentFinderConditionId)))
        {
            if (c)
            {
                if (ImGui.Selectable("Every duty", statsDuty < 0)) statsDuty = -1;
                for (var i = 0; i < TreasureDuties.All.Count; i++)
                    if (ImGui.Selectable(plugin.DutyName(TreasureDuties.All[i].ContentFinderConditionId), statsDuty == i)) statsDuty = i;
            }
        }
        using (var more = ImRaii.TreeNode("More filters"))
        {
            if (!more) return;
            ImGui.SetNextItemWidth(200 * ImGui.GetIO().FontGlobalScale);
            using (var c = ImRaii.Combo("Zone", statsZone == 0 ? "Every zone" : plugin.TerritoryName(statsZone)))
            {
                if (c)
                {
                    if (ImGui.Selectable("Every zone", statsZone == 0)) statsZone = 0;
                    foreach (var z in all.Select(m => m.TerritoryId).Distinct().OrderBy(plugin.TerritoryName))
                        if (ImGui.Selectable(plugin.TerritoryName(z) + "##z" + z, statsZone == z)) statsZone = z;
                }
            }
            ImGui.SetNextItemWidth(200 * ImGui.GetIO().FontGlobalScale);
            using (var c = ImRaii.Combo("Map owner", statsOwner.Length == 0 ? "Anyone" : PlayerLabel(statsOwner)))
            {
                if (c)
                {
                    if (ImGui.Selectable("Anyone", statsOwner.Length == 0)) statsOwner = "";
                    foreach (var o in all.Select(m => m.Owner).OfType<string>().Distinct().Order())
                        if (ImGui.Selectable(PlayerLabel(o) + "##o" + o, statsOwner == o)) statsOwner = o;
                }
            }
            ImGui.SetNextItemWidth(200 * ImGui.GetIO().FontGlobalScale);
            ImGui.InputTextWithHint("With party member", "name (part of it is enough)", ref statsMember, 40);
            ImGui.Checkbox("Solo only", ref statsSolo);
            ImGui.SameLine(); ImGui.Checkbox("Full clears only", ref statsCleared);
            ImGui.SameLine(); ImGui.Checkbox("Must have loot", ref statsLoot);
            ImGui.Checkbox("Show deleted", ref statsDeleted);
            ImGui.SameLine(); ImGui.Checkbox("This character only", ref statsMineChar);
            ImGui.SameLine(); Kos.HelpMarker("Only map nights recorded while you were logged in on this character.");
        }
    }

    // ---- duty progress (F12, F13) ----

    private void DrawDutyProgress(HistoryData statsData)
    {
        ImGui.Checkbox("Clear sequence", ref showSequence);
        ImGui.SameLine(); ImGui.Checkbox("Wipes", ref showWipes);
        ImGui.SameLine(); ImGui.Checkbox("Hide stages nobody reached", ref omitEmpty);
        var stats = DutyStats.All(statsData);
        if (stats.Count == 0) { Kos.EmptyState("No runs match."); return; }
        using var child = ImRaii.Child("##duties", Vector2.Zero);
        foreach (var s in stats)
        {
            Kos.Card("duty" + s.Duty.ContentFinderConditionId, KosColor.FoxfireGold, () =>
            {
                ImGui.TextUnformatted(plugin.DutyName(s.Duty.ContentFinderConditionId));
                Kos.KeyValue("Runs", s.Runs.ToString());
                Kos.KeyValue("Final room", s.FinalRate.Text);
                Kos.KeyValue("Cleared", s.ClearRate.Text);
                Kos.KeyValue("Runs since last clear", s.RunsSinceLastClear.ToString());
                if (showSequence && s.ClearSequence.Count > 0) Kos.KeyValue("Clear sequence", string.Join(", ", s.ClearSequence));
                if (showWipes) Kos.KeyValue("Wipes / ended early", $"{s.Wipes} / {s.Failed}");
                Kos.KeyValue("Gil (yours)", s.Gil.ToString("N0"));
                using (var t = ImRaii.Table("##st" + s.Duty.ContentFinderConditionId, 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
                {
                    if (t)
                    {
                        ImGui.TableSetupColumn(s.Duty.Shape == DutyShape.Doors ? "Chamber" : "Stage");
                        ImGui.TableSetupColumn("Reached");
                        ImGui.TableSetupColumn("From all runs");
                        ImGui.TableSetupColumn("From the stage before");
                        ImGui.TableHeadersRow();
                        foreach (var st in s.Stages)
                        {
                            if (omitEmpty && st.Reached == 0) continue;
                            ImGui.TableNextRow();
                            ImGui.TableNextColumn(); ImGui.TextUnformatted(st.Stage == s.Duty.Stages ? $"{st.Stage} (final)" : st.Stage.ToString());
                            ImGui.TableNextColumn(); ImGui.TextUnformatted(st.Reached.ToString());
                            ImGui.TableNextColumn(); ImGui.TextUnformatted(st.FromTotal.Text);
                            ImGui.TableNextColumn(); ImGui.TextUnformatted(st.FromPrevious.Text);
                        }
                    }
                }
                if (s.Summons.Count > 0)
                    ImGui.TextDisabled("Summons: " + string.Join(", ", s.Summons.Select(x => $"{x.Tier} {x.Count}" + (x.Saved > 0 ? $" ({x.Saved} saved)" : ""))));
                if (s.FeverDreams > 0) ImGui.TextDisabled($"Fever dreams: {s.FeverDreams}");
            });
        }
    }

    // ---- loot (F14) ----

    private void DrawLoot(HistoryData statsData)
    {
        ImGui.Checkbox("Mine only", ref statsMineLoot);
        var region = plugin.Config.MarketPrices ? plugin.PriceRegion : null;
        var prices = region is null ? null : plugin.Prices.ForRegion(region);
        var rows = LootStats.Summarise(statsData.Loot, prices, statsMineLoot);
        ImGui.SameLine();
        if (MaterialKos.Button("Copy CSV", MaterialButton.Text, FontAwesomeIcon.Copy))
        {
            pendingCopy = LootStats.Csv(rows, plugin.ItemCategory, plugin.ItemName);
            exportNote = $"Loot CSV copied ({rows.Count} rows).";
        }
        if (region is not null)
        {
            ImGui.SameLine();
            if (MaterialKos.Button(plugin.Prices.Busy ? "Fetching..." : "Fetch prices", MaterialButton.Tonal, FontAwesomeIcon.Coins) && !plugin.Prices.Busy)
                if (!plugin.Prices.Fetch(region, rows.Select(r => r.ItemId))) exportNote = "Nothing to fetch (all priced in the last 90 min, or no region yet).";
            if (plugin.Prices.LastError is { } err) ImGui.TextColored(ImGuiColors.DalamudRed, "Universalis: " + err);
        }
        if (exportNote.Length > 0) ImGui.TextDisabled(exportNote);
        if (rows.Count == 0) { Kos.EmptyState("No loot recorded."); return; }
        var cols = prices is null ? 5 : 7;
        using var table = ImRaii.Table("##loot", cols, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.SizingStretchProp);
        if (!table) return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch, 4);
        ImGui.TableSetupColumn("Quality", ImGuiTableColumnFlags.WidthStretch, 1);
        ImGui.TableSetupColumn("On the loot list", ImGuiTableColumnFlags.WidthStretch, 1.4f);
        ImGui.TableSetupColumn("Obtained", ImGuiTableColumnFlags.WidthStretch, 1.2f);
        ImGui.TableSetupColumn("By you", ImGuiTableColumnFlags.WidthStretch, 1);
        if (prices is not null) { ImGui.TableSetupColumn("Unit price"); ImGui.TableSetupColumn("Value"); }
        ImGui.TableHeadersRow();
        foreach (var r in rows)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn(); ImGui.TextUnformatted(plugin.ItemName(r.ItemId));
            ImGui.TableNextColumn(); ImGui.TextUnformatted(r.Hq ? "HQ" : "NQ");
            ImGui.TableNextColumn(); ImGui.TextUnformatted(r.Dropped.ToString());
            ImGui.TableNextColumn(); ImGui.TextUnformatted(r.Obtained.ToString());
            ImGui.TableNextColumn(); ImGui.TextUnformatted(r.ObtainedByMe.ToString());
            if (prices is null) continue;
            ImGui.TableNextColumn(); ImGui.TextUnformatted(PriceService.Format(r.UnitPrice));
            ImGui.TableNextColumn(); ImGui.TextUnformatted(PriceService.Format(r.Value));
        }
    }

    // ---- maps and runs (F15) ----

    private void DrawMapList(IReadOnlyList<MapEntry> maps)
    {
        if (MaterialKos.Button("Copy maps CSV", MaterialButton.Text, FontAwesomeIcon.Copy)) { pendingCopy = Export.MapsCsv(maps, plugin.RankName); exportNote = $"{maps.Count} maps copied."; }
        ImGui.SameLine();
        Pager(ref mapsPage, maps.Count);
        using var table = ImRaii.Table("##allmaps", 6, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.SizingStretchProp);
        if (!table || plugin.Tracker is not { } tr) return;
        ImGui.TableSetupScrollFreeze(0, 1);
        foreach (var h in new[] { "Time", "Owner", "Map", "Zone", "Portal", "" }) ImGui.TableSetupColumn(h);
        ImGui.TableHeadersRow();
        foreach (var m in maps.Skip(mapsPage * HistorySnapshot.PageSize).Take(HistorySnapshot.PageSize))
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.Selectable($"{m.Time.ToLocalTime():yyyy-MM-dd HH:mm}##am{m.Id}", false, ImGuiSelectableFlags.SpanAllColumns);
            MapContextMenu(tr, m);
            ImGui.TableNextColumn(); ImGui.TextUnformatted(m.Owner is null ? "unknown" : PlayerLabel(m.Owner) + (m.OwnerInferred ? " *" : ""));
            ImGui.TableNextColumn(); ImGui.TextUnformatted(MapLabel(m));
            ImGui.TableNextColumn(); ImGui.TextUnformatted(plugin.TerritoryName(m.TerritoryId));
            ImGui.TableNextColumn(); ImGui.TextUnformatted(m.Portal ? (m.DutyCfc is { } c ? plugin.DutyName(c) : "portal") : "–");
            ImGui.TableNextColumn(); ImGui.TextDisabled(m.Deleted ? "deleted" : m.Manual ? "by hand" : "");
        }
    }

    private void DrawRunList(IReadOnlyList<RunEntry> runs)
    {
        if (MaterialKos.Button("Copy runs CSV", MaterialButton.Text, FontAwesomeIcon.Copy)) { pendingCopy = Export.RunsCsv(runs); exportNote = $"{runs.Count} runs copied."; }
        ImGui.SameLine();
        Pager(ref runsPage, runs.Count);
        using var table = ImRaii.Table("##allruns", 5, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.SizingStretchProp);
        if (!table) return;
        ImGui.TableSetupScrollFreeze(0, 1);
        foreach (var h in new[] { "Start", "Duty", "Stage", "Outcome", "Gil" }) ImGui.TableSetupColumn(h);
        ImGui.TableHeadersRow();
        foreach (var r in runs.Skip(runsPage * HistorySnapshot.PageSize).Take(HistorySnapshot.PageSize))
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn(); ImGui.TextUnformatted(r.Start.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
            ImGui.TableNextColumn(); ImGui.TextUnformatted(plugin.DutyName(r.ContentFinderConditionId));
            ImGui.TableNextColumn(); ImGui.TextUnformatted($"{r.StageReached} / {r.Duty?.Stages}");
            ImGui.TableNextColumn(); ImGui.TextUnformatted(r.Cleared ? "cleared" : r.Failed ? "ended early" : r.Wiped ? "wiped" : r.End is null ? "in progress" : "left");
            ImGui.TableNextColumn(); ImGui.TextUnformatted(r.Gil.ToString("N0"));
        }
    }

    private static void Pager(ref int page, int count)
    {
        var pages = HistorySnapshot.PageCount(count);
        page = Math.Clamp(page, 0, pages - 1);
        if (ImGui.ArrowButton("##prev" + count, ImGuiDir.Left) && page > 0) page--;
        ImGui.SameLine();
        ImGui.TextUnformatted($"{page + 1} / {pages} ({count})");
        ImGui.SameLine();
        if (ImGui.ArrowButton("##next" + count, ImGuiDir.Right) && page < pages - 1) page++;
    }

    // ---- data quality (N9) ----

    private void DrawQuality(HistoryData statsData)
    {
        var issues = DataQuality.Find(statsData, DateTimeOffset.UtcNow);
        if (issues.Count == 0) { Kos.EmptyState("Nothing to fix."); return; }
        ImGui.TextWrapped($"{issues.Count} entries need a look. Right-click a map in the Maps tab (or tonight's list) to give it an owner or a grade.");
        foreach (var g in issues.GroupBy(i => i.Kind)) ImGui.TextDisabled($"{g.Key}: {g.Count()}");
        using var table = ImRaii.Table("##quality", 3, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.SizingStretchProp);
        if (!table) return;
        ImGui.TableSetupScrollFreeze(0, 1);
        foreach (var h in new[] { "When", "What", "Detail" }) ImGui.TableSetupColumn(h);
        ImGui.TableHeadersRow();
        foreach (var i in issues.Take(300))
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn(); ImGui.TextUnformatted(i.Time.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
            ImGui.TableNextColumn(); ImGui.TextUnformatted(i.Kind.ToString());
            ImGui.TableNextColumn(); ImGui.TextWrapped(i.Detail);
        }
    }
}