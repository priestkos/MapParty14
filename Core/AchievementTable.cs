namespace MapParty14.Core;

/// <summary>What a Treasure Hunt achievement counts.</summary>
public enum AchievementKind
{
    /// <summary>Decipher maps of one grade and open their coffers (Arg = TreasureHuntRank row). Your own maps only.</summary>
    Dig = 0,

    /// <summary>Raid a treasure dungeon N times (Arg = ContentFinderCondition id).</summary>
    Run = 1,

    /// <summary>Reach the final room of a treasure dungeon N times (Arg = ContentFinderCondition id).</summary>
    Final = 2,
}

public readonly record struct AchievementDef(uint Id, AchievementKind Kind, uint Arg);

/// <summary>
/// The 99 achievements in AchievementCategory 6 (Treasure Hunt) of the installed client, read with Lumina on
/// 2026-12-16 and classified from their English descriptions. All are Type 1 (a counter); the target count
/// (Data[0]) and the name are read from the client's sheet at run time, so only the kind and argument live here.
/// "I Can Dig It I" (timeworn leather) is listed as rank 1; the sheet also has a rank 0 for the same map name.
/// </summary>
public static class AchievementTable
{
    public static readonly IReadOnlyList<AchievementDef> All =
    [
        new(878, AchievementKind.Dig, 1), // I Can Dig It I (target 3)
        new(879, AchievementKind.Dig, 2), // I Can Dig It II (target 5)
        new(880, AchievementKind.Dig, 3), // I Can Dig It III (target 10)
        new(881, AchievementKind.Dig, 4), // I Can Dig It IV (target 20)
        new(882, AchievementKind.Dig, 5), // No Stone Unturned (target 20)
        new(1019, AchievementKind.Dig, 7), // Unhide and Seek (target 20)
        new(1298, AchievementKind.Dig, 9), // I Can Dig It V (target 20)
        new(1299, AchievementKind.Dig, 10), // I Can Dig It VI (target 20)
        new(1300, AchievementKind.Dig, 11), // I Can Dig It VII (target 20)
        new(1548, AchievementKind.Run, 179), // Life Aquatic I (target 1)
        new(1549, AchievementKind.Run, 179), // Life Aquatic II (target 5)
        new(1550, AchievementKind.Run, 179), // Life Aquatic III (target 10)
        new(1551, AchievementKind.Run, 179), // Life Aquatic IV (target 20)
        new(1552, AchievementKind.Final, 179), // The Slow Regard of Stolen Things I (target 1)
        new(1553, AchievementKind.Final, 179), // The Slow Regard of Stolen Things II (target 5)
        new(1554, AchievementKind.Final, 179), // The Slow Regard of Stolen Things III (target 10)
        new(1555, AchievementKind.Final, 179), // The Slow Regard of Stolen Things IV (target 20)
        new(1942, AchievementKind.Dig, 12), // I Can Dig It VIII (target 20)
        new(1943, AchievementKind.Dig, 13), // I Can Dig It IX (target 20)
        new(1944, AchievementKind.Run, 268), // Raider of the Lost Canals I (target 1)
        new(1945, AchievementKind.Run, 268), // Raider of the Lost Canals II (target 5)
        new(1946, AchievementKind.Run, 268), // Raider of the Lost Canals III (target 10)
        new(1947, AchievementKind.Run, 268), // Raider of the Lost Canals IV (target 20)
        new(1948, AchievementKind.Final, 268), // The Deep End I (target 1)
        new(1949, AchievementKind.Final, 268), // The Deep End II (target 5)
        new(1950, AchievementKind.Final, 268), // The Deep End III (target 10)
        new(1951, AchievementKind.Final, 268), // The Deep End IV (target 20)
        new(1980, AchievementKind.Run, 276), // Raider of the Hidden Canals I (target 1)
        new(1981, AchievementKind.Run, 276), // Raider of the Hidden Canals II (target 5)
        new(1982, AchievementKind.Run, 276), // Raider of the Hidden Canals III (target 10)
        new(1983, AchievementKind.Run, 276), // Raider of the Hidden Canals IV (target 20)
        new(1984, AchievementKind.Final, 276), // The Deeper End I (target 1)
        new(1985, AchievementKind.Final, 276), // The Deeper End II (target 5)
        new(1986, AchievementKind.Final, 276), // The Deeper End III (target 10)
        new(1987, AchievementKind.Final, 276), // The Deeper End IV (target 20)
        new(2132, AchievementKind.Run, 586), // Raider of the Shifting Altars I (target 1)
        new(2133, AchievementKind.Run, 586), // Raider of the Shifting Altars II (target 5)
        new(2134, AchievementKind.Run, 586), // Raider of the Shifting Altars III (target 10)
        new(2135, AchievementKind.Run, 586), // Raider of the Shifting Altars IV (target 20)
        new(2136, AchievementKind.Final, 586), // The Deepest End I (target 1)
        new(2137, AchievementKind.Final, 586), // The Deepest End II (target 5)
        new(2138, AchievementKind.Final, 586), // The Deepest End III (target 10)
        new(2139, AchievementKind.Final, 586), // The Deepest End IV (target 20)
        new(2396, AchievementKind.Dig, 17), // I Can Dig It X (target 20)
        new(2397, AchievementKind.Dig, 18), // I Can Dig It XI (target 20)
        new(2401, AchievementKind.Run, 688), // Beauty and Its Beasts I (target 1)
        new(2402, AchievementKind.Run, 688), // Beauty and Its Beasts II (target 5)
        new(2403, AchievementKind.Run, 688), // Beauty and Its Beasts III (target 10)
        new(2404, AchievementKind.Run, 688), // Beauty and Its Beasts IV (target 20)
        new(2405, AchievementKind.Final, 688), // Happily Treasure After I (target 1)
        new(2406, AchievementKind.Final, 688), // Happily Treasure After II (target 5)
        new(2407, AchievementKind.Final, 688), // Happily Treasure After III (target 10)
        new(2408, AchievementKind.Final, 688), // Happily Treasure After IV (target 20)
        new(2740, AchievementKind.Run, 745), // The Dancing Prisoners I (target 1)
        new(2741, AchievementKind.Run, 745), // The Dancing Prisoners II (target 5)
        new(2742, AchievementKind.Run, 745), // The Dancing Prisoners III (target 10)
        new(2743, AchievementKind.Run, 745), // The Dancing Prisoners IV (target 20)
        new(2744, AchievementKind.Final, 745), // Away with the Fae I (target 1)
        new(2745, AchievementKind.Final, 745), // Away with the Fae II (target 5)
        new(2746, AchievementKind.Final, 745), // Away with the Fae III (target 10)
        new(2747, AchievementKind.Final, 745), // Away with the Fae IV (target 20)
        new(3010, AchievementKind.Dig, 21), // I Can Dig It XII (target 20)
        new(3011, AchievementKind.Dig, 22), // I Can Dig It XIII (target 20)
        new(3012, AchievementKind.Run, 819), // My Way or the Hyperway I (target 1)
        new(3013, AchievementKind.Run, 819), // My Way or the Hyperway II (target 5)
        new(3014, AchievementKind.Run, 819), // My Way or the Hyperway III (target 10)
        new(3015, AchievementKind.Run, 819), // My Way or the Hyperway IV (target 20)
        new(3016, AchievementKind.Final, 819), // Milk Those Ways I (target 1)
        new(3017, AchievementKind.Final, 819), // Milk Those Ways II (target 5)
        new(3018, AchievementKind.Final, 819), // Milk Those Ways III (target 10)
        new(3019, AchievementKind.Final, 819), // Milk Those Ways IV (target 20)
        new(3210, AchievementKind.Run, 909), // On the Proteion I (target 1)
        new(3211, AchievementKind.Run, 909), // On the Proteion II (target 5)
        new(3212, AchievementKind.Run, 909), // On the Proteion III (target 10)
        new(3213, AchievementKind.Run, 909), // On the Proteion IV (target 20)
        new(3214, AchievementKind.Final, 909), // Let None but Gymnasts Enter Here I (target 1)
        new(3215, AchievementKind.Final, 909), // Let None but Gymnasts Enter Here II (target 5)
        new(3216, AchievementKind.Final, 909), // Let None but Gymnasts Enter Here III (target 10)
        new(3217, AchievementKind.Final, 909), // Let None but Gymnasts Enter Here IV (target 20)
        new(3243, AchievementKind.Dig, 24), // I Can Dig It XIV (target 20)
        new(3547, AchievementKind.Dig, 27), // I Can Dig It XV (target 20)
        new(3548, AchievementKind.Dig, 28), // I Can Dig It XVI (target 20)
        new(3549, AchievementKind.Run, 993), // Legends of the Hidden Treasure I (target 1)
        new(3550, AchievementKind.Run, 993), // Legends of the Hidden Treasure II (target 5)
        new(3551, AchievementKind.Run, 993), // Legends of the Hidden Treasure III (target 10)
        new(3552, AchievementKind.Run, 993), // Legends of the Hidden Treasure IV (target 20)
        new(3553, AchievementKind.Final, 993), // Stay Gold, Cenote I (target 1)
        new(3554, AchievementKind.Final, 993), // Stay Gold, Cenote II (target 5)
        new(3555, AchievementKind.Final, 993), // Stay Gold, Cenote III (target 10)
        new(3556, AchievementKind.Final, 993), // Stay Gold, Cenote IV (target 20)
        new(3778, AchievementKind.Dig, 30), // I Can Dig It XVII (target 20)
        new(3779, AchievementKind.Run, 1060), // Dreaming in Neon I (target 1)
        new(3780, AchievementKind.Run, 1060), // Dreaming in Neon II (target 5)
        new(3781, AchievementKind.Run, 1060), // Dreaming in Neon III (target 10)
        new(3782, AchievementKind.Run, 1060), // Dreaming in Neon IV (target 20)
        new(3783, AchievementKind.Final, 1060), // Viva Vault Oneiron I (target 1)
        new(3784, AchievementKind.Final, 1060), // Viva Vault Oneiron II (target 5)
        new(3785, AchievementKind.Final, 1060), // Viva Vault Oneiron III (target 10)
        new(3786, AchievementKind.Final, 1060), // Viva Vault Oneiron IV (target 20)
    ];

    /// <summary>
    /// MapParty14's own count toward an achievement, from its history. Dig counts your maps of that grade whose coffer
    /// was opened (owner = you); Run counts runs of that duty; Final counts runs that reached its final stage. The game's
    /// own counter starts from your first map ever, this one from the day MapParty14 was installed.
    /// </summary>
    public static int OwnCount(AchievementDef def, IEnumerable<MapEntry> maps, IEnumerable<RunEntry> runs, string? me) => def.Kind switch
    {
        AchievementKind.Dig => me is null ? 0 : maps.Count(m => m.Used && !m.Deleted && m.Rank == def.Arg && !m.RankInferred && Players.Same(m.Owner, me)),
        AchievementKind.Run => runs.Count(r => r.ContentFinderConditionId == def.Arg),
        AchievementKind.Final => runs.Count(r => r.ContentFinderConditionId == def.Arg && r.ReachedFinal),
        _ => 0,
    };
}
