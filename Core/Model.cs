namespace MapParty14.Core;

/// <summary>
/// A map night: everything recorded between its start and end belongs to it. <see cref="Character"/> is the player key
/// of the character that recorded it (null for nights from before schema 2), for "current character only" (F18).
/// </summary>
public sealed record SessionEntry(long Id, DateTimeOffset Start, DateTimeOffset? End, string Label, string? Character = null);

/// <summary>
/// One treasure map that was used (its coffer dug up), yours or a party member's.
/// <see cref="Owner"/> is a player key ("First Last@World", see <see cref="Players"/>). <see cref="OwnerInferred"/>
/// means the owner was matched from where the coffer was dug (the nearest map link a party member posted), not read
/// from the game. <see cref="Deciphered"/> is known only for your own maps.
/// <see cref="Rank"/> is a TreasureHuntRank row; when <see cref="RankInferred"/> it came from the dig spot, and
/// <see cref="RankCandidates"/> lists every grade that spot belongs to ("24,26") when there is more than one.
/// <see cref="DutyCfc"/> is the treasure dungeon its portal led to (from the "A portal has appeared" line).
/// </summary>
public sealed record MapEntry(
    long Id,
    long SessionId,
    DateTimeOffset Time,
    string? Owner,
    bool OwnerInferred,
    uint? Rank,
    bool RankInferred,
    uint TerritoryId,
    bool Deciphered,
    bool Used,
    bool Portal,
    string? Note = null,
    uint? DutyCfc = null,
    string? RankCandidates = null,
    float? X = null,
    float? Z = null,
    bool Deleted = false,
    bool Manual = false)
{
    public bool IsThief => Rank == MapRanks.Thief;

    /// <summary>The grades in <see cref="RankCandidates"/>, or just <see cref="Rank"/>.</summary>
    public IReadOnlyList<uint> Candidates => RankCandidates is { Length: > 0 } c
        ? c.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(uint.Parse).ToList()
        : Rank is { } r ? [r] : [];

    public bool RankAmbiguous => Candidates.Count > 1;
}

/// <summary>
/// One treasure dungeon run. <see cref="StageReached"/> is 1 on entry and counts up per stage entered.
/// <see cref="Cleared"/>: the duty was completed (its last stage beaten). <see cref="Failed"/>: the run ended early
/// (wrong door, devoured, party ejected).
/// </summary>
public sealed record RunEntry(
    long Id,
    long? MapId,
    long SessionId,
    uint ContentFinderConditionId,
    DateTimeOffset Start,
    DateTimeOffset? End,
    int StageReached,
    bool Wiped,
    long Gil,
    bool Cleared = false,
    bool Failed = false,
    string? Owner = null)
{
    public TreasureDuty? Duty => TreasureDuties.FromCfc(ContentFinderConditionId);
    public bool ReachedFinal => Duty?.IsFinal(StageReached) ?? false;
}

/// <summary>What happened at one point of a run.</summary>
public enum CheckpointKind
{
    /// <summary>Doors: the gate to stage <see cref="CheckpointEntry.Stage"/> opened.</summary>
    Gate = 1,
    /// <summary>A stage was beaten (cages empty, trial passed, summon dispelled, all enemies defeated).</summary>
    Cleared = 2,
    /// <summary>A summon appeared (roulette or slots).</summary>
    Summon = 3,
    /// <summary>The abomination or ephemeral observer left: the stage is passed without its reward.</summary>
    Retreat = 4,
    /// <summary>Slots: a fever dream started.</summary>
    Fever = 5,
    /// <summary>Slots: a fever dream ended.</summary>
    FeverEnd = 6,
    /// <summary>The run ended early (devoured, wrong door, "has ended").</summary>
    Failed = 7,
    /// <summary>The duty was completed.</summary>
    Completed = 8,
    /// <summary>The party wiped.</summary>
    Wiped = 9,
}

/// <summary>Summon grades, shared by the roulette and slot duties.</summary>
public enum SummonTier
{
    None = 0,
    Lesser = 1,
    Greater = 2,
    Elder = 3,
    /// <summary>Slots only: "its final fantasy".</summary>
    Final = 4,
    Abomination = 5,
    /// <summary>"The circles shift": a gold summon.</summary>
    Shift = 6,
    /// <summary>"The invocation fails!": the summon that ends the run unless something drives it off.</summary>
    Failed = 7,
}

public sealed record CheckpointEntry(
    long Id,
    long RunId,
    DateTimeOffset Time,
    int Stage,
    CheckpointKind Kind,
    SummonTier Tier = SummonTier.None,
    uint BNpcName = 0,
    bool Saved = false);

/// <summary>
/// One loot line. <see cref="Dropped"/> rows come from "has been added to the loot list" (what the party could
/// roll on); the others are what someone obtained. Item 1 is gil. <see cref="Recipient"/> is a player key or null
/// when unknown; <see cref="Mine"/> marks your own.
/// </summary>
public sealed record LootEntry(
    long Id,
    long SessionId,
    long? MapId,
    long? RunId,
    DateTimeOffset Time,
    uint ItemId,
    bool Hq,
    int Quantity,
    string? Recipient,
    bool Mine,
    bool Dropped = false);

/// <summary>A map link a player posted in chat, in world coordinates (MapLinkPayload RawX/RawY ÷ 1000).</summary>
public sealed record MapLinkEntry(
    long Id,
    string Player,
    uint TerritoryId,
    uint MapId,
    float X,
    float Z,
    DateTimeOffset Time,
    bool Cleared = false);

/// <summary>Someone who was in your party during a session.</summary>
public sealed record MemberEntry(long SessionId, string Player, DateTimeOffset FirstSeen, DateTimeOffset LastSeen);

/// <summary>Everything in the history at once, for the stats, filters and exports (all lists oldest first).</summary>
public sealed record HistoryData(
    IReadOnlyList<SessionEntry> Sessions,
    IReadOnlyList<MapEntry> Maps,
    IReadOnlyList<RunEntry> Runs,
    IReadOnlyList<CheckpointEntry> Checkpoints,
    IReadOnlyList<LootEntry> Loot,
    IReadOnlyList<MemberEntry> Members)
{
    public static HistoryData Empty { get; } = new([], [], [], [], [], []);
}

/// <summary>Player keys: "First Last@World", world by name so exports read without the sheet.</summary>
public static class Players
{
    public static string Key(string name, string world) => world.Length == 0 ? name : $"{name}@{world}";

    public static string Name(string key)
    {
        var i = key.IndexOf('@');
        return i < 0 ? key : key[..i];
    }

    public static string World(string key)
    {
        var i = key.IndexOf('@');
        return i < 0 ? "" : key[(i + 1)..];
    }

    /// <summary>Same player when the names match and either side has no world or both worlds match.</summary>
    public static bool Same(string? a, string? b)
    {
        if (a is null || b is null) return false;
        if (string.Equals(a, b, StringComparison.Ordinal)) return true;
        if (!string.Equals(Name(a), Name(b), StringComparison.Ordinal)) return false;
        var wa = World(a);
        var wb = World(b);
        return wa.Length == 0 || wb.Length == 0 || wa == wb;
    }
}
