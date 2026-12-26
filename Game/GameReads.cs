using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using MapParty14.Core;
using TreasureObject = FFXIVClientStructs.FFXIV.Client.Game.Object.Treasure;
using AchievementStruct = FFXIVClientStructs.FFXIV.Client.Game.UI.Achievement;

namespace MapParty14.Game;

/// <summary>A coffer object seen in the object table, copied out as plain values.</summary>
public sealed record CofferSnapshot(uint EntityId, uint BaseId, string Name, float Distance, string State, string Kind, uint[] LootableItemIds);

/// <summary>What the probe window shows: copied each framework tick while the window is open, read in Draw.</summary>
public sealed record GameSnapshot(
    uint TerritoryId,
    uint ContentFinderConditionId,
    TreasureDuty? Duty,
    string? DirectorType,
    System.Numerics.Vector3? Position,
    IReadOnlyList<CofferSnapshot> Coffers);

/// <summary>
/// Read-only game state. No hooks and no signatures of our own. Everything here runs on the framework thread, reads
/// fresh pointers each call (nothing native is cached across frames), and copies the values out.
/// </summary>
public static unsafe class GameReads
{
    public static GameSnapshot Snapshot(IClientState clientState, IObjectTable objects)
    {
        var territory = (uint)clientState.TerritoryType;
        var gm = GameMain.Instance();
        uint cfc = gm is null ? 0u : gm->CurrentContentFinderConditionId;
        string? director = null;
        var ef = EventFramework.Instance();
        if (ef is not null)
        {
            var icd = ef->GetInstanceContentDirector();
            if (icd is not null) director = icd->InstanceContentType.ToString();
        }

        var coffers = new List<CofferSnapshot>();
        var me = objects.LocalPlayer;
        foreach (var o in objects)
        {
            if (o.ObjectKind != ObjectKind.Treasure) continue;
            var t = (TreasureObject*)o.Address;
            if (t is null) continue;
            var n = Math.Min((int)t->ItemCount, 16);
            var items = new uint[n];
            for (var i = 0; i < n; i++) items[i] = t->LootableItemIds[i];
            var dist = me is null ? float.NaN : System.Numerics.Vector3.Distance(me.Position, o.Position);
            coffers.Add(new CofferSnapshot(o.EntityId, o.BaseId, o.Name.TextValue, dist, t->State.ToString(), t->CofferKind.ToString(), items));
        }
        return new GameSnapshot(territory, cfc, TreasureDuties.FromCfc(cfc), director, me?.Position, coffers);
    }

    /// <summary>
    /// Your own deciphered map, from EventItemManager (ClientStructs member functions: a direct call, not a hook).
    /// Called only from a button press. What they return with no map held is not known yet; the probe records it.
    /// </summary>
    public static (uint Rank, ushort SpotSubKey)? MyMap()
    {
        var m = FFXIVClientStructs.FFXIV.Client.Game.EventItemManager.Instance();
        if (m is null) return null;
        return (m->GetTreasureHuntRank(), m->GetTreasureSpotSubKey());
    }

    /// <summary>True once the game has the achievement list (it loads when the Achievements window is opened).</summary>
    public static bool AchievementsLoaded()
    {
        var a = AchievementStruct.Instance();
        return a is not null && a->State == AchievementStruct.AchievementState.Loaded;
    }

    /// <summary>Completion of one achievement, or null while the list is not loaded.</summary>
    public static bool? AchievementDone(uint id)
    {
        var a = AchievementStruct.Instance();
        if (a is null || a->State != AchievementStruct.AchievementState.Loaded) return null;
        return a->IsComplete((int)id);
    }
}
