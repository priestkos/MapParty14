using Dalamud.Configuration;
using Dalamud.Game.Text;

namespace MapParty14;

/// <summary>Where the "Map links by zone" table sits (Map Party Assist F8).</summary>
public enum ZoneTableMode
{
    Docked = 0,
    Undocked = 1,
    Hidden = 2,
}

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 2;

    /// <summary>Frosted glass behind the window (KosLib). Off by default.</summary>
    public bool FrostedWindow { get; set; }

    /// <summary>Universalis prices for loot (decision 8: off by default).</summary>
    public bool MarketPrices { get; set; }

    /// <summary>Start the probe recording on load, so a whole map night is captured without remembering the command.</summary>
    public bool ProbeOnLoad { get; set; }

    /// <summary>Record maps, runs and loot automatically. On by default; off leaves only manual entries.</summary>
    public bool Tracking { get; set; } = true;

    /// <summary>A map night ends on its own after this many hours without a map (Map Party Assist archives after 24).</summary>
    public float SessionIdleHours { get; set; } = 2f;

    /// <summary>
    /// Channels whose map links count. An array, not a list: Dalamud's Json.NET appends to a pre-filled list on load,
    /// which would duplicate the defaults every start.
    /// </summary>
    public XivChatType[] LinkChannels { get; set; } =
        [XivChatType.Party, XivChatType.CrossParty, XivChatType.Alliance, XivChatType.Say, XivChatType.Yell, XivChatType.Shout, XivChatType.TellIncoming];

    /// <summary>Only take links from people in your party (and yourself). On by default: shouts and FATE links stay out.</summary>
    public bool LinksFromPartyOnly { get; set; } = true;

    /// <summary>Keep a player's first link until it is cleared (Map Party Assist "don't overwrite map links").</summary>
    public bool DontOverwriteLinks { get; set; }

    /// <summary>Clear the owner's link once their map is recorded (Map Party Assist does).</summary>
    public bool ClearLinkWhenDug { get; set; } = true;

    /// <summary>Highlight links in your current zone (F6).</summary>
    public bool HighlightZone { get; set; } = true;

    /// <summary>Highlight the link closest to you (F6).</summary>
    public bool HighlightClosest { get; set; } = true;

    /// <summary>"End map night" needs a double click (Map Party Assist "require double click to clear").</summary>
    public bool DoubleClickToEnd { get; set; }

    public ZoneTableMode ZoneTable { get; set; } = ZoneTableMode.Docked;

    /// <summary>Hide the zone table when no links are posted.</summary>
    public bool HideZoneTableWhenEmpty { get; set; }

    /// <summary>
    /// Allow the two party-chat buttons (announce a link F7, post my map N3). Off by default: MapParty14 posts nothing
    /// unless this is on, and then only when you press one of those buttons, one line at a time, 2 s apart.
    /// </summary>
    public bool AllowPartyChat { get; set; }

    /// <summary>Announce message (Map Party Assist's MapLinkChat; placeholders &lt;name&gt; &lt;firstname&gt; &lt;fullname&gt;, &lt;flag&gt; for the game).</summary>
    public string AnnounceTemplate { get; set; } = Core.ChatLines.DefaultAnnounce;

    public string MyMapTemplate { get; set; } = Core.ChatLines.DefaultMyMap;

    /// <summary>A toast when a party member posts a map link in your zone (N12). Local only.</summary>
    public bool ToastLinkInZone { get; set; } = true;

    /// <summary>The same notice as an Echo line in your chat log (printed locally, never sent).</summary>
    public bool EchoLinkInZone { get; set; }

    /// <summary>The small run strip inside a treasure dungeon (N7).</summary>
    public bool DutyStrip { get; set; } = true;

    /// <summary>Show what a coffer near you holds before it is opened (N10), when the game has filled it in.</summary>
    public bool CofferPeek { get; set; } = true;

    /// <summary>What the route keeps smallest (N4).</summary>
    public Core.RouteGoal RouteGoal { get; set; } = Core.RouteGoal.Fastest;
    public bool UseRoutePreviews { get; set; }

    /// <summary>Your riding/flying speed as last measured (y/s); null until measured.</summary>
    public double? MeasuredYalmsPerSecond { get; set; }

    /// <summary>Your loading screen as last measured (s); null until measured.</summary>
    public double? MeasuredLoadSeconds { get; set; }

    public void Normalize()
    {
        if (MeasuredYalmsPerSecond is { } v && (!double.IsFinite(v) || v < 1 || v > 60)) MeasuredYalmsPerSecond = null;
        if (MeasuredLoadSeconds is { } l && (!double.IsFinite(l) || l < 0.5 || l > 120)) MeasuredLoadSeconds = null;
        if (!Enum.IsDefined(RouteGoal)) RouteGoal = Core.RouteGoal.Fastest;
        if (Version < 2) Version = 2;
        if (!float.IsFinite(SessionIdleHours) || SessionIdleHours < 0.25f) SessionIdleHours = 2f;
        if (SessionIdleHours > 48) SessionIdleHours = 48;
        LinkChannels = (LinkChannels ?? []).Distinct().ToArray();
    }
}
