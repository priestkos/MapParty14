using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using KosLib;
using MapParty14.Core;

namespace MapParty14;

/// <summary>
/// N7: a small strip inside a treasure dungeon. The stage you are on, the last summon, and your own history for the
/// next step ("to stage 4: 48 % (99/205)") from runs MapParty14 recorded before this one. It shows your history only;
/// it does not predict doors or summons. Hidden outside the 10 treasure dungeons and when switched off.
/// </summary>
public sealed class DutyStripWindow : Window, IDisposable
{
    private readonly Plugin plugin;
    private KosTheme.Scope? theme;
    private long statsVersion = -1;
    private long statsAt;
    private uint statsCfc;
    private long statsRun = -1;
    private DutyStat? stat;

    public DutyStripWindow(Plugin plugin) : base("MapParty14 run###MapParty14Strip",
        ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoCollapse)
    {
        this.plugin = plugin;
        RespectCloseHotkey = false;
        Position = new Vector2(80, 300);
        PositionCondition = ImGuiCond.FirstUseEver;
    }

    public override bool DrawConditions() => plugin.Config.DutyStrip && plugin.Tracker?.Run is { Duty: not null };

    public override void PreDraw()
    {
        theme?.Dispose();
        theme = KosTheme.PushWindow(KosAccent.KosMos, material: true, frosted: plugin.Config.FrostedWindow);
    }

    public override void PostDraw()
    {
        theme?.Dispose();
        theme = null;
    }

    public override void Draw()
    {
        if (plugin.Tracker is not { Run: { Duty: { } duty } run } tr) return;
        Refresh(tr, run, duty);
        ImGui.TextUnformatted(plugin.DutyName(duty.ContentFinderConditionId));
        Kos.Pips(tr.Stage.Stage, duty.Stages, KosColor.FoxfireGold);
        ImGui.SameLine();
        ImGui.TextUnformatted($"stage {tr.Stage.Stage} of {duty.Stages}{(tr.Stage.Cleared ? ", cleared" : tr.Stage.Failed ? ", over" : "")}");
        if (tr.LastCheckpoint is { Kind: CheckpointKind.Summon } c)
            ImGui.TextDisabled($"{c.Tier} {plugin.BNpcName(c.BNpcName)}{(c.Saved ? " (saved)" : "")}");
        if (stat is { } s && !tr.Stage.Cleared && !tr.Stage.Failed && tr.Stage.Stage < duty.Stages)
        {
            var next = s.Stages.FirstOrDefault(x => x.Stage == tr.Stage.Stage + 1);
            if (next is not null) ImGui.TextUnformatted($"Your runs to stage {next.Stage}: {next.FromPrevious.Text}");
            ImGui.TextDisabled($"Clears: {s.ClearRate.Text}");
        }
        else if (stat is null) ImGui.TextDisabled("No earlier runs of this duty recorded.");
        if (run.Gil > 0) ImGui.TextDisabled($"Gil this run: {run.Gil:N0}");
    }

    /// <summary>The duty's stats from earlier runs (this run left out), reloaded at most every 5 s and only when something changed.</summary>
    private void Refresh(Tracker tr, RunEntry run, TreasureDuty duty)
    {
        var now = Environment.TickCount64;
        if (plugin.Store is null) return;
        if (statsCfc == duty.ContentFinderConditionId && statsRun == run.Id && (statsVersion == tr.Version || now - statsAt < 5000)) return;
        statsAt = now;
        statsVersion = tr.Version;
        statsCfc = duty.ContentFinderConditionId;
        statsRun = run.Id;
        var runs = plugin.Store.Runs().Where(r => r.ContentFinderConditionId == duty.ContentFinderConditionId && r.Id != run.Id).ToList();
        stat = runs.Count == 0 ? null : DutyStats.For(duty, runs, plugin.Store.Checkpoints().Where(c => c.RunId != run.Id), plugin.Store.Loot());
    }

    public void Dispose() => theme?.Dispose();
}
