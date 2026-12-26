using Dalamud.Game.Chat;
using Dalamud.Game.DutyState;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Plugin.Services;
using MapParty14.Core;

namespace MapParty14.Game;

/// <summary>
/// Feeds the pure <see cref="Tracker"/> from the game: LogMessage ids (no text matching), map links and loot lines
/// from chat payloads, IDutyState, zone changes and the party list. Listen-only: no hook, nothing suppressed or
/// sent. Every handler copies plain values out at once and never keeps Dalamud's event objects; every handler is
/// guarded so a fault is logged and tracking carries on.
/// </summary>
public sealed class TrackerHost : IDisposable
{
    private readonly Plugin plugin;
    private readonly IChatGui chat;
    private readonly IDutyState duty;
    private readonly IClientState clientState;
    private readonly IPlayerState playerState;
    private readonly IPartyList party;
    private readonly IObjectTable objects;
    private readonly IPluginLog log;
    private readonly List<(long MapId, long Due)> confirms = [];
    private long nextSecond;
    private bool attached;

    public Tracker Tracker { get; }

    /// <summary>Talk channels whose map links count (Map Party Assist's set: party, alliance, say, yell, shout, incoming tells).</summary>
    public static readonly XivChatType[] LinkChannelChoices =
    [
        XivChatType.Party, XivChatType.CrossParty, XivChatType.Alliance, XivChatType.Say, XivChatType.Yell,
        XivChatType.Shout, XivChatType.TellIncoming,
    ];

    public TrackerHost(Plugin plugin, Tracker tracker, IChatGui chat, IDutyState duty, IClientState clientState, IPlayerState playerState, IPartyList party, IObjectTable objects, IPluginLog log)
    {
        this.plugin = plugin;
        Tracker = tracker;
        this.chat = chat;
        this.duty = duty;
        this.clientState = clientState;
        this.playerState = playerState;
        this.party = party;
        this.objects = objects;
        this.log = log;
    }

    public void Attach()
    {
        if (attached) return;
        attached = true;
        chat.LogMessage += OnLogMessage;
        chat.ChatMessage += OnChatMessage;
        duty.DutyStarted += OnDutyStarted;
        duty.DutyCompleted += OnDutyCompleted;
        duty.DutyWiped += OnDutyWiped;
        clientState.TerritoryChanged += OnTerritory;
        Guard("restore", () =>
        {
            Tracker.Me = MeKey();
            var cfc = plugin.CurrentCfc();
            Tracker.Restore(DateTimeOffset.UtcNow, cfc);
            if (TreasureDuties.FromCfc(cfc) is not null) Tracker.DutyEntered(DateTimeOffset.UtcNow, cfc);
        });
    }

    public void Detach()
    {
        if (!attached) return;
        attached = false;
        clientState.TerritoryChanged -= OnTerritory;
        duty.DutyWiped -= OnDutyWiped;
        duty.DutyCompleted -= OnDutyCompleted;
        duty.DutyStarted -= OnDutyStarted;
        chat.ChatMessage -= OnChatMessage;
        chat.LogMessage -= OnLogMessage;
    }

    public void Dispose() => Detach();

    /// <summary>Framework tick: party list, own key, delayed map checks and the tracker's clock, about once a second.</summary>
    public void Update()
    {
        if (!attached) return;
        var now = Environment.TickCount64;
        for (var i = confirms.Count - 1; i >= 0; i--)
        {
            if (now < confirms[i].Due) continue;
            var id = confirms[i].MapId;
            confirms.RemoveAt(i);
            Guard("confirm my map", () => Tracker.ConfirmMyMap(id, plugin.ReadMyMapInfo()));
        }
        if (now < nextSecond) return;
        nextSecond = now + 1000;
        Guard("tick", () =>
        {
            Tracker.Me = MeKey();
            if (playerState.IsLoaded) Tracker.Party(DateTimeOffset.UtcNow, PartyKeys());
            Tracker.Tick(DateTimeOffset.UtcNow);
        });
    }

    // ---- handlers ----

    private void OnLogMessage(ILogMessage m)
    {
        Guard("log message", () =>
        {
            var id = m.LogMessageId;
            if (!LogSignals.Known(id)) return;
            var nums = new List<uint>(m.ParameterCount);
            foreach (var p in m.Parameters) nums.Add(p.IsString ? 0u : p.UIntValue);
            if (LogSignals.Parse(id, nums) is not { } s) return;
            var t = DateTimeOffset.UtcNow;
            var territory = (uint)clientState.TerritoryType;
            switch (s.Kind)
            {
                case SignalKind.CofferFound or SignalKind.PortalFound:
                    if (TreasureDuties.FromTerritory(territory) is not null) return; // coffers inside a dungeon are not maps
                    var pos = objects.LocalPlayer?.Position;
                    var mine = plugin.ReadMyMapInfo();
                    var map = Tracker.CofferFound(t, territory, pos?.X, pos?.Z, s.Kind == SignalKind.PortalFound, mine);
                    if (mine is not null) confirms.Add((map.Id, Environment.TickCount64 + 3000));
                    break;
                case SignalKind.MapCrumbled:
                    Tracker.MapCrumbled(t, s.Arg, territory);
                    break;
                case SignalKind.PortalAppeared:
                    Tracker.PortalAppeared(t, s.Arg, territory);
                    break;
                default:
                    Tracker.Signal(t, s);
                    break;
            }
        });
    }

    private void OnChatMessage(IHandleableChatMessage m)
    {
        var kind = m.LogKind;
        if (kind == XivChatType.LootNotice) { Guard("loot line", () => Loot(m.Sender, m.Message)); return; }
        if (!plugin.Config.LinkChannels.Contains(kind)) return;
        var link = m.Message.Payloads.OfType<MapLinkPayload>().FirstOrDefault();
        if (link is null) return;
        var terr = link.TerritoryType.RowId;
        var mapId = link.Map.RowId;
        var (rx, rz) = (link.RawX, link.RawY);
        var poster = SenderKey(m.Sender);
        Guard("map link", () =>
        {
            if (poster is null) return;
            var me = Tracker.Me;
            var fromMe = me is not null && Players.Same(poster, me);
            if (plugin.Config.LinksFromPartyOnly && !fromMe && !Tracker.Members.Any(p => Players.Same(p, poster))) return;
            var key = fromMe ? me! : Tracker.Members.FirstOrDefault(p => Players.Same(p, poster)) ?? poster;
            var entry = new MapLinkEntry(0, key, terr, mapId, rx / 1000f, rz / 1000f, DateTimeOffset.UtcNow);
            if (Tracker.LinkPosted(entry)) plugin.OnLinkPosted(entry);
        });
    }

    private void Loot(SeString sender, SeString message)
    {
        var payloads = message.Payloads;
        var itemIndex = payloads.FindIndex(p => p is ItemPayload);
        if (itemIndex < 0) return;
        var item = (ItemPayload)payloads[itemIndex];
        var before = string.Concat(payloads.Take(itemIndex).OfType<TextPayload>().Select(t => t.Text));
        var after = string.Concat(payloads.Skip(itemIndex + 1).OfType<TextPayload>().Select(t => t.Text));
        var qty = LootText.Quantity(before, after, clientState.ClientLanguage == Dalamud.Game.ClientLanguage.Japanese);
        var who = payloads.OfType<PlayerPayload>().FirstOrDefault();
        string? recipient = who is null ? null : Players.Key(who.PlayerName, who.World.ValueNullable?.Name.ExtractText() ?? "");
        if (recipient is null)
        {
            // No player link: a party member's name at the start of the line, otherwise the line is yours ("You obtain").
            var text = message.TextValue;
            recipient = Tracker.Members.FirstOrDefault(p => text.StartsWith(Players.Name(p), StringComparison.Ordinal));
        }
        var mine = recipient is null || (Tracker.Me is { } me && Players.Same(recipient, me));
        var (id, hq) = LogSignals.SplitHq(item.RawItemId);
        if (item.IsHQ) hq = true;
        Tracker.Loot(DateTimeOffset.UtcNow, recipient, mine, id, hq, qty);
    }

    private void OnDutyStarted(IDutyStateEventArgs a)
    {
        var cfc = a.ContentFinderCondition.RowId;
        Guard("duty started", () => Tracker.DutyEntered(DateTimeOffset.UtcNow, cfc));
    }

    private void OnDutyCompleted(IDutyStateEventArgs a) => Guard("duty completed", () => Tracker.DutyCompleted(DateTimeOffset.UtcNow));

    private void OnDutyWiped(IDutyStateEventArgs a) => Guard("duty wiped", () => Tracker.DutyWiped(DateTimeOffset.UtcNow));

    private void OnTerritory(uint territory) => Guard("zone change", () =>
    {
        if (territory == 0) return; // logging out: keep the run open so it is picked up again
        if (Tracker.Run is { Duty: { } d } && d.TerritoryId != territory) Tracker.LeftDuty(DateTimeOffset.UtcNow);
    });

    // ---- helpers ----

    private string? MeKey() => playerState.IsLoaded ? Players.Key(playerState.CharacterName, playerState.HomeWorld.ValueNullable?.Name.ExtractText() ?? "") : null;

    private List<string> PartyKeys()
    {
        var list = new List<string>(party.Length);
        foreach (var p in party)
        {
            var name = p.Name.TextValue;
            if (name.Length == 0) continue;
            list.Add(Players.Key(name, p.World.ValueNullable?.Name.ExtractText() ?? ""));
        }
        return list;
    }

    /// <summary>The poster of a chat line: its player link, or you when the sender carries your name and no link (your own lines).</summary>
    private string? SenderKey(SeString sender)
    {
        var pp = sender.Payloads.OfType<PlayerPayload>().FirstOrDefault();
        if (pp is not null) return Players.Key(pp.PlayerName, pp.World.ValueNullable?.Name.ExtractText() ?? "");
        var text = sender.TextValue;
        if (Tracker.Me is { } me && text.Contains(Players.Name(me), StringComparison.Ordinal)) return me;
        var member = Tracker.Members.FirstOrDefault(p => text.Contains(Players.Name(p), StringComparison.Ordinal));
        return member;
    }

    private void Guard(string what, Action a)
    {
        try { a(); }
        catch (Exception e) { log.Error(e, $"Tracker: {what} failed."); }
    }
}
