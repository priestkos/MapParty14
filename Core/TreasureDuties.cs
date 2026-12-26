namespace MapParty14.Core;

/// <summary>How a treasure dungeon moves you on: doors you pick, a roulette, or slots.</summary>
public enum DutyShape
{
    Doors = 0,
    Roulette = 1,
    Slots = 2,
}

/// <summary>One treasure dungeon. <see cref="Stages"/> counts every stage including the final one.</summary>
public sealed record TreasureDuty(uint ContentFinderConditionId, uint TerritoryId, string Name, DutyShape Shape, int Stages)
{
    /// <summary>A run that got to the last stage reached the final room (chamber, sluice, platform, play...).</summary>
    public bool IsFinal(int stageReached) => stageReached >= Stages;
}

/// <summary>
/// The ten treasure dungeons. Content and territory ids were read from the installed client's
/// ContentFinderCondition sheet (ContentType 9) with Lumina on 2026-12-16; they match XIVAPI. Shapes and stage counts
/// are those of Map Party Assist (wrath16/MapPartyAssist, MIT, DutyManager.cs at b332d0d).
/// Names are English labels for logs and exports; the window shows the client's own name from the sheet.
/// </summary>
public static class TreasureDuties
{
    public static readonly IReadOnlyList<TreasureDuty> All =
    [
        new(179, 558, "The Aquapolis", DutyShape.Doors, 7),
        new(268, 712, "The Lost Canals of Uznair", DutyShape.Doors, 7),
        new(276, 725, "The Hidden Canals of Uznair", DutyShape.Doors, 7),
        new(586, 794, "The Shifting Altars of Uznair", DutyShape.Roulette, 5),
        new(688, 879, "The Dungeons of Lyhe Ghiah", DutyShape.Doors, 5),
        new(745, 924, "The Shifting Oubliettes of Lyhe Ghiah", DutyShape.Roulette, 5),
        new(819, 1000, "The Excitatron 6000", DutyShape.Doors, 5),
        new(909, 1123, "The Shifting Gymnasion Agonon", DutyShape.Roulette, 5),
        new(993, 1209, "Cenote Ja Ja Gural", DutyShape.Doors, 5),
        new(1060, 1279, "Vault Oneiron", DutyShape.Slots, 5),
    ];

    private static readonly Dictionary<uint, TreasureDuty> ByCfc = All.ToDictionary(d => d.ContentFinderConditionId);
    private static readonly Dictionary<uint, TreasureDuty> ByTerritory = All.ToDictionary(d => d.TerritoryId);

    public static TreasureDuty? FromCfc(uint cfc) => ByCfc.GetValueOrDefault(cfc);
    public static TreasureDuty? FromTerritory(uint territory) => ByTerritory.GetValueOrDefault(territory);
}

/// <summary>Map grades the counts single out. Ids are TreasureHuntRank rows in the installed client.</summary>
public static class MapRanks
{
    /// <summary>Timeworn Thief's Map (TreasureHuntRank 14, key item "Fabled Thief's Map").</summary>
    public const uint Thief = 14;
}
