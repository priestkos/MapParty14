using Dalamud.Game.Chat;
using Dalamud.Game.DutyState;
using Dalamud.Game.Inventory;
using Dalamud.Game.Inventory.InventoryEventArgTypes;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;
using MapParty14.Core;

namespace MapParty14.Game;

/// <summary>
/// Milestone 0's probe: while recording, every LogMessage (id, parameters, source/target), every non-talk chat line,
/// talk-channel lines that carry a map link, inventory changes, duty events and zone changes go to a JSONL file.
/// It only listens: no hook, nothing suppressed or changed, nothing sent. The file is local and holds the names of the
/// players in those lines; it never leaves the machine.
/// </summary>
public sealed class ProbeRecorder : IDisposable
{
    private readonly IChatGui chat;
    private readonly IGameInventory inventory;
    private readonly IDutyState duty;
    private readonly IClientState clientState;
    private readonly IDataManager data;
    private readonly IPluginLog log;
    private readonly Func<uint> currentCfc;

    public ProbeLog Log { get; } = new();

    // Channels where players talk. Their lines are recorded only when they carry a map link.
    private static readonly HashSet<XivChatType> TalkChannels =
    [
        XivChatType.Say, XivChatType.Shout, XivChatType.TellOutgoing, XivChatType.TellIncoming, XivChatType.Party,
        XivChatType.Alliance, XivChatType.Ls1, XivChatType.Ls2, XivChatType.Ls3, XivChatType.Ls4, XivChatType.Ls5,
        XivChatType.Ls6, XivChatType.Ls7, XivChatType.Ls8, XivChatType.FreeCompany, XivChatType.NoviceNetwork,
        XivChatType.CustomEmote, XivChatType.StandardEmote, XivChatType.Yell, XivChatType.CrossParty, XivChatType.PvPTeam,
        XivChatType.CrossLinkShell1, XivChatType.CrossLinkShell2, XivChatType.CrossLinkShell3, XivChatType.CrossLinkShell4,
        XivChatType.CrossLinkShell5, XivChatType.CrossLinkShell6, XivChatType.CrossLinkShell7, XivChatType.CrossLinkShell8,
    ];

    public ProbeRecorder(IChatGui chat, IGameInventory inventory, IDutyState duty, IClientState clientState, IDataManager data, IPluginLog log, Func<uint> currentCfc)
    {
        this.chat = chat;
        this.inventory = inventory;
        this.duty = duty;
        this.clientState = clientState;
        this.data = data;
        this.log = log;
        this.currentCfc = currentCfc;
    }

    public void Start(string folder)
    {
        if (Log.Recording) return;
        Log.Start(folder, DateTimeOffset.UtcNow);
        chat.LogMessage += OnLogMessage;
        chat.ChatMessage += OnChatMessage;
        inventory.InventoryChanged += OnInventory;
        duty.DutyStarted += OnDutyStarted;
        duty.DutyWiped += OnDutyWiped;
        duty.DutyRecommenced += OnDutyRecommenced;
        duty.DutyCompleted += OnDutyCompleted;
        clientState.TerritoryChanged += OnTerritory;
        Write("probe-start", new() { ["version"] = typeof(ProbeRecorder).Assembly.GetName().Version?.ToString() });
    }

    public void Stop()
    {
        if (!Log.Recording) return;
        Write("probe-stop", new());
        clientState.TerritoryChanged -= OnTerritory;
        duty.DutyCompleted -= OnDutyCompleted;
        duty.DutyRecommenced -= OnDutyRecommenced;
        duty.DutyWiped -= OnDutyWiped;
        duty.DutyStarted -= OnDutyStarted;
        inventory.InventoryChanged -= OnInventory;
        chat.ChatMessage -= OnChatMessage;
        chat.LogMessage -= OnLogMessage;
        Log.Stop();
    }

    /// <summary>Adds a line by hand (the window's "Read my map" result, a note).</summary>
    public void Write(string kind, Dictionary<string, object?> fields)
    {
        if (!Log.Recording) return;
        Log.Add(kind, ProbeLog.Line(kind, DateTimeOffset.UtcNow, (uint)clientState.TerritoryType, currentCfc(), fields));
    }

    public void Flush()
    {
        try { Log.Flush(); }
        catch (Exception e)
        {
            log.Error(e, "Probe write failed; recording stopped.");
            Stop();
        }
    }

    // ---- handlers: copy plain values out at once, never keep the event objects ----

    private void OnLogMessage(ILogMessage m)
    {
        try
        {
            var pars = new List<object?>(m.ParameterCount);
            foreach (var p in m.Parameters) pars.Add(p.IsString ? p.StringValue.ExtractText() : p.UIntValue);
            var template = data.GetExcelSheet<LogMessage>().TryGetRow(m.LogMessageId, out var row) ? row.Text.ExtractText() : null;
            Write("log", new()
            {
                ["id"] = m.LogMessageId,
                ["template"] = template,
                ["params"] = pars,
                ["source"] = Entity(m.SourceEntity),
                ["target"] = Entity(m.TargetEntity),
            });
        }
        catch (Exception e) { log.Warning(e, "Probe: LogMessage copy failed."); }
    }

    private static Dictionary<string, object?>? Entity(ILogMessageEntity? e) => e is null ? null : new()
    {
        ["name"] = e.Name.ExtractText(),
        ["world"] = e.HomeWorldId,
        ["isPlayer"] = e.IsPlayer,
        ["objStrId"] = e.ObjStrId,
    };

    private void OnChatMessage(IHandleableChatMessage m)
    {
        try
        {
            var link = m.Message.Payloads.OfType<MapLinkPayload>().FirstOrDefault();
            var talk = TalkChannels.Contains(m.LogKind);
            if (talk && link is null) return;
            Write("chat", new()
            {
                ["type"] = m.LogKind.ToString(),
                ["typeId"] = (int)(ushort)m.LogKind,
                ["sender"] = m.Sender.TextValue,
                ["text"] = m.Message.TextValue,
                ["mapLink"] = link is null ? null : new Dictionary<string, object?>
                {
                    ["territory"] = link.TerritoryType.RowId,
                    ["map"] = link.Map.RowId,
                    ["rawX"] = link.RawX,
                    ["rawY"] = link.RawY,
                },
            });
        }
        catch (Exception e) { log.Warning(e, "Probe: chat copy failed."); }
    }

    private void OnInventory(IReadOnlyCollection<InventoryEventArgs> events)
    {
        try
        {
            foreach (var ev in events)
            {
                var it = ev.Item;
                Write("inventory", new()
                {
                    ["event"] = ev.Type.ToString(),
                    ["item"] = it.ItemId,
                    ["qty"] = it.Quantity,
                    ["hq"] = it.IsHq,
                    ["container"] = it.ContainerType.ToString(),
                    ["slot"] = it.InventorySlot,
                });
            }
        }
        catch (Exception e) { log.Warning(e, "Probe: inventory copy failed."); }
    }

    private static Dictionary<string, object?> DutyFields(IDutyStateEventArgs a) => new()
    {
        ["dutyTerritory"] = a.TerritoryType.RowId,
        ["dutyCfc"] = a.ContentFinderCondition.RowId,
        ["eventHandler"] = a.EventHandlerId,
    };

    private void OnDutyStarted(IDutyStateEventArgs a) => Write("duty-started", DutyFields(a));
    private void OnDutyWiped(IDutyStateEventArgs a) => Write("duty-wiped", DutyFields(a));
    private void OnDutyRecommenced(IDutyStateEventArgs a) => Write("duty-recommenced", DutyFields(a));
    private void OnDutyCompleted(IDutyStateEventArgs a) => Write("duty-completed", DutyFields(a));
    private void OnTerritory(uint t) => Write("territory", new() { ["to"] = t });

    public void Dispose() => Stop();
}
