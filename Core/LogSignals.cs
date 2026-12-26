namespace MapParty14.Core;

public enum SignalKind
{
    /// <summary>3759 with lnum1 0: "You discover a treasure coffer!" One per map dug up.</summary>
    CofferFound,
    /// <summary>3759 with lnum1 1: "You discover a teleportation portal!" (a map that gives a portal at once).</summary>
    PortalFound,
    /// <summary>3770 "A portal has appeared." <see cref="LogSignal.Arg"/> = InstanceContent row of its duty.</summary>
    PortalAppeared,
    /// <summary>3766 / 4405 "&lt;map&gt; crumbles into dust." <see cref="LogSignal.Arg"/> = the map's item id.</summary>
    MapCrumbled,
    /// <summary>6998 / 9365 "The gate to the Nth chamber opens." <see cref="LogSignal.Stage"/> = the stage entered.</summary>
    GateOpened,
    /// <summary>3777 / 3800 cages empty, 9360 / 9366 with lnum1 0, 11270 all enemies defeated.</summary>
    StageCleared,
    /// <summary>9360 / 9366 with lnum1 1: the summon (abomination, ephemeral observer) retreats.</summary>
    StageRetreat,
    /// <summary>9352 / 9353 / 11269: a summon appears. <see cref="LogSignal.Arg"/> = BNpcName.</summary>
    Summon,
    /// <summary>11262 fever dream starts.</summary>
    FeverStart,
    /// <summary>11265 / 11274 fever dream ends.</summary>
    FeverEnd,
    /// <summary>9354 devoured, 9355 party wakes far from the altars.</summary>
    Ejected,
    /// <summary>1534 "&lt;duty&gt; has ended." <see cref="LogSignal.Arg"/> = InstanceContent row.</summary>
    DutyEnded,
    /// <summary>1258 "You obtain N gil." <see cref="LogSignal.Arg"/> = gil.</summary>
    Gil,
    /// <summary>2164 "You obtain N &lt;currency&gt;." <see cref="LogSignal.Arg"/> = item, <see cref="LogSignal.Arg2"/> = quantity.</summary>
    Currency,
    /// <summary>1254 "&lt;item&gt; has been added to the loot list." Arg = item (HQ above 1,000,000), Arg2 = quantity.</summary>
    LootListed,
}

public sealed record LogSignal(SignalKind Kind, int Stage = 0, SummonTier Tier = SummonTier.None, uint Arg = 0, uint Arg2 = 0, bool Saved = false);

/// <summary>
/// Turns a game LogMessage (id + numeric parameters) into what it means for map tracking, with no text matching, so
/// it works in every client language. The ids and the meaning of each parameter are read from the LogMessage sheet's
/// own templates in the installed client (2026-12-21), e.g. 9353 is
/// <c>switch(lnum1, invocation fails, lesser "appears...", greater "appears.", elder, abomination, circles shift)</c>.
/// The ids 6998/9365/3777/3800/9352/9360/9366/11262/11265/11269/11270/11274 are the ones Map Party Assist names in
/// its source comments (wrath16/MapPartyAssist, MIT, DutyManager.cs at b332d0d). Seen live on 2026-12-21 (one EN
/// night, Shifting Gymnasion): 3759, 3770, 9350, 9352, 9353, 9354, 9366, 1534, 1254, 1258, 2164.
/// Parameters are given as numbers in the order the message carries them; a string parameter counts as 0.
/// </summary>
public static class LogSignals
{
    /// <summary>The ids <see cref="Parse"/> understands; anything else is ignored before its parameters are copied.</summary>
    public static readonly IReadOnlySet<uint> Ids = new HashSet<uint>
    {
        3759, 3770, 3766, 4405, 6998, 9365, 3777, 3800, 11270, 9360, 9366, 9353, 9352, 11269, 11262, 11265, 11274,
        9354, 9355, 1534, 1258, 2164, 1254,
    };

    public static bool Known(uint id) => Ids.Contains(id);

    public static LogSignal? Parse(uint id, IReadOnlyList<uint> n)
    {
        uint P(int i) => i < n.Count ? n[i] : 0u;
        return id switch
        {
            3759 => new LogSignal(P(0) == 0 ? SignalKind.CofferFound : SignalKind.PortalFound),
            3770 => new LogSignal(SignalKind.PortalAppeared, Arg: P(0)),
            3766 or 4405 => new LogSignal(SignalKind.MapCrumbled, Arg: P(0)),
            6998 or 9365 => P(0) >= 1 ? new LogSignal(SignalKind.GateOpened, Stage: (int)P(0) + 1) : null,
            3777 or 3800 or 11270 => new LogSignal(SignalKind.StageCleared),
            9360 or 9366 => new LogSignal(P(0) == 0 ? SignalKind.StageCleared : SignalKind.StageRetreat),
            9353 => RouletteTier(P(0)) is { } t ? new LogSignal(SignalKind.Summon, Tier: t, Arg: P(1)) : null,
            9352 => RouletteTier(P(0)) is { } t2 ? new LogSignal(SignalKind.Summon, Tier: t2, Arg: P(1), Arg2: P(2), Saved: true) : null,
            11269 => SlotsTier(P(0)) is { } t3 ? new LogSignal(SignalKind.Summon, Tier: t3, Arg: P(1)) : null,
            11262 => new LogSignal(SignalKind.FeverStart),
            11265 => new LogSignal(SignalKind.FeverEnd),
            11274 => new LogSignal(SignalKind.FeverEnd, Arg: P(1)),
            9354 or 9355 => new LogSignal(SignalKind.Ejected, Arg: P(0)),
            1534 => new LogSignal(SignalKind.DutyEnded, Arg: P(0)),
            1258 => new LogSignal(SignalKind.Gil, Arg: P(0)),
            2164 => new LogSignal(SignalKind.Currency, Arg: P(1), Arg2: P(0)),
            1254 => P(0) != 0 ? new LogSignal(SignalKind.LootListed, Arg: P(0), Arg2: Math.Max(1u, P(1))) : null,
            _ => null,
        };
    }

    /// <summary>9352 / 9353 lnum1: 1 fails, 2 lesser, 3 greater, 4 elder, 5 abomination, 6 circles shift.</summary>
    public static SummonTier? RouletteTier(uint v) => v switch
    {
        1 => SummonTier.Failed,
        2 => SummonTier.Lesser,
        3 => SummonTier.Greater,
        4 => SummonTier.Elder,
        5 => SummonTier.Abomination,
        6 => SummonTier.Shift,
        _ => null,
    };

    /// <summary>11269 lnum1: 1 lesser notion, 2 greater fancy, 3 elder imagining, 4 final fantasy.</summary>
    public static SummonTier? SlotsTier(uint v) => v switch
    {
        1 => SummonTier.Lesser,
        2 => SummonTier.Greater,
        3 => SummonTier.Elder,
        4 => SummonTier.Final,
        _ => null,
    };

    /// <summary>Item ids above 1,000,000 are the HQ version of the item.</summary>
    public static (uint Item, bool Hq) SplitHq(uint item) => item > 1_000_000 ? (item - 1_000_000, true) : (item, false);
}

/// <summary>
/// How a run moves on, from its signals. Doors: the stage is the gate last opened. Roulette and slots: one stage per
/// stage beaten (trial passed, summon retreated, fever dream over), so the stage entered is passes + 1. Every count is
/// capped at the duty's stage count. Cleared comes from the duty completing (IDutyState) or the last stage beaten.
/// </summary>
public readonly record struct StageState(int Stage, int Passes, bool Cleared, bool Failed)
{
    public static StageState Start => new(1, 0, false, false);

    public StageState Apply(TreasureDuty duty, LogSignal s)
    {
        var st = this;
        switch (s.Kind)
        {
            case SignalKind.GateOpened when duty.Shape == DutyShape.Doors:
                st = st with { Stage = Math.Clamp(Math.Max(st.Stage, s.Stage), 1, duty.Stages) };
                break;
            case SignalKind.StageCleared when duty.Shape == DutyShape.Doors:
                if (st.Stage >= duty.Stages) st = st with { Cleared = true };
                st = st with { Passes = Math.Max(st.Passes, st.Stage) };
                break;
            case SignalKind.StageCleared:
            case SignalKind.StageRetreat:
            case SignalKind.FeverEnd when duty.Shape == DutyShape.Slots:
                var passes = st.Passes + 1;
                st = st with { Passes = passes, Stage = Math.Clamp(passes + 1, 1, duty.Stages), Cleared = st.Cleared || passes >= duty.Stages };
                break;
            case SignalKind.Ejected:
            case SignalKind.DutyEnded:
                if (!st.Cleared) st = st with { Failed = true };
                break;
        }
        return st;
    }

    public StageState Completed(TreasureDuty duty) => this with { Stage = duty.Stages, Cleared = true, Failed = false };
}
