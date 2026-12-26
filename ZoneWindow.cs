using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using KosLib;

namespace MapParty14;

/// <summary>The undocked "Map links by zone" table (Map Party Assist's zone window, F8). Shown when Settings say undocked.</summary>
public sealed class ZoneWindow : Window, IDisposable
{
    private readonly Plugin plugin;
    private readonly MainWindow main;
    private KosTheme.Scope? theme;

    public ZoneWindow(Plugin plugin, MainWindow main) : base("Map links by zone###MapParty14Zones")
    {
        this.plugin = plugin;
        this.main = main;
        Size = new Vector2(360, 200);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override bool DrawConditions() => plugin.Config.ZoneTable == ZoneTableMode.Undocked
        && !(plugin.Config.HideZoneTableWhenEmpty && (plugin.Tracker?.Links.Snapshot.Count ?? 0) == 0);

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

    public override void Draw() => main.DrawZoneWindowBody();

    public void Dispose() => theme?.Dispose();
}
