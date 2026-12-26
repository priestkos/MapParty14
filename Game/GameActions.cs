using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace MapParty14.Game;

/// <summary>
/// The few things MapParty14 does to the game, each only from a button press and on the framework thread:
/// set the map flag, post a line to party chat, and teleport. All are FFXIVClientStructs
/// member functions (maintained signatures, no hook and no signature of our own), the same ones the family's
/// StripDeathroll14 (chat) and Atlas14 (flag) use. Nothing here runs on a timer or on load.
/// </summary>
public static unsafe class GameActions
{
    // What the game's own sanitiser may keep; a line it would change is dropped, never sent altered (family rule).
    private const AllowedEntities TextEntities = AllowedEntities.UppercaseLetters | AllowedEntities.LowercaseLetters |
        AllowedEntities.Numbers | AllowedEntities.SpecialCharacters | AllowedEntities.CharacterList |
        AllowedEntities.OtherCharacters | AllowedEntities.Payloads | AllowedEntities.Unknown9 | AllowedEntities.CJK;

    /// <summary>Sets the map flag at a world position (AgentMap.SetFlagMapMarker), without opening the map.</summary>
    public static bool SetFlag(uint territoryId, uint mapId, float x, float z)
    {
        var agent = AgentMap.Instance();
        if (agent is null || territoryId == 0 || mapId == 0) return false;
        agent->SetFlagMapMarker(territoryId, mapId, new Vector3(x, 0, z));
        return true;
    }

    /// <summary>Posts a plugin-built line (already guarded by ChatLines and IsClean). Only from the framework tick.</summary>
    public static bool Send(string text)
    {
        var ui = UIModule.Instance();
        if (ui is null) return false;
        var utf8 = Utf8String.FromString(text);
        ui->ProcessChatBoxEntry(utf8);
        utf8->Dtor(true);
        return true;
    }

    /// <summary>True when the game's sanitiser leaves the text unchanged.</summary>
    public static bool IsClean(string text)
    {
        var utf8 = Utf8String.FromString(text);
        utf8->SanitizeString(TextEntities);
        var clean = utf8->ToString() == text;
        utf8->Dtor(true);
        return clean;
    }

    /// <summary>Teleports to an aetheryte (Telepo.Teleport, sub-index 0). The game itself refuses one you have not attuned to.</summary>
    public static bool Teleport(uint aetheryteId)
    {
        var t = Telepo.Instance();
        return t is not null && aetheryteId != 0 && t->Teleport(aetheryteId, 0);
    }
}
