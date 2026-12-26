namespace MapParty14.Core;

// Ported from KosHome's Aetherpath (Apps/Aetherpath/Core/TravelMaths.cs at 7e6a5a0, same author), so MapParty14 can
// price a teleport from any zone, not only from where you stand. TeleportFee is unchanged apart from the namespace;
// FeeDiscount drops SecondsLeft (unused here); FeeMap and FeeCheck restate Aetherpath's GameData.TeleportBase and CostModel.ApplyFeeFormula without Dalamud.

/// <summary>One territory's row of the TerritoryTypeTelepo sheet: where it sits on the teleport fee map.</summary>
public readonly record struct TelepoPoint(ushort X, ushort Y, ushort Expansion, byte Relay);

/// <summary>One cross-region hop in the TelepoRelay sheet: leave through Enter, arrive at Exit, plus a flat Cost.</summary>
public readonly record struct TelepoHop(uint Enter, uint Exit, ushort Cost);

/// <summary>One TelepoRelay row: the hop to each other region, and the X distance at which its map wraps round.</summary>
public sealed class TelepoRelayRow
{
    public uint Wrap { get; init; }

    public IReadOnlyList<TelepoHop> Hops { get; init; } = Array.Empty<TelepoHop>();
}

/// <summary>
/// The game's teleport fee, reproduced from the installed client (Telepo.GetTeleportCost, client 2026.11.25,
/// disassembled read-only for Aetherpath) and its two sheets. Aetherpath's tests check it against the 34 fees the
/// official forum listed for Endwalker; <see cref="FeeCheck"/> checks it against the live teleport list before it is
/// trusted.
/// <list type="bullet">
/// <item>Same fee region: one leg. Different regions: leg to the region's gateway + the hop's flat cost + leg from
/// the other side's gateway.</item>
/// <item>A leg: straight-line distance on the fee map (X wraps round past <c>Wrap</c>), scaled by 1.0 or by
/// (600 + both expansions) / 1000 once those sum to 400 or more, then /5 + 100.</item>
/// <item>Above 1,000 the rest is halved. Then favored /2 (housing /4), then the bonus multiplier %, all floored.</item>
/// <item>A territory missing from the sheet costs a flat 999 (times the bonus, no favored discount), as in the client.</item>
/// </list>
/// </summary>
public static class TeleportFee
{
    public const long MissingTerritoryFee = 999;

    public static long Leg(TelepoPoint a, TelepoPoint b, uint wrap)
    {
        long dx = Math.Abs((long)a.X - b.X);
        if (dx > wrap && dx < 2L * wrap)
            dx = 2L * wrap - dx;
        long dy = (long)a.Y - b.Y;
        var dist = (long)Math.Sqrt((double)(dx * dx + dy * dy));
        long scale = a.Expansion + b.Expansion >= 400 ? a.Expansion + b.Expansion + 600 : 1000;
        return ((dist * scale / 1000) + 500) / 5;
    }

    /// <summary>
    /// The fee before any discount or bonus (the 1,000+ halving already applied). Null when a territory is missing
    /// from the fee map: the client then charges a flat 999 (times the bonus), with no favored discount.
    /// </summary>
    public static long? Base(
        uint fromTerritory,
        uint toTerritory,
        Func<uint, TelepoPoint?> point,
        Func<byte, TelepoRelayRow?> relay)
    {
        if (point(fromTerritory) is not { } from || point(toTerritory) is not { } to)
            return null;
        if (relay(from.Relay) is not { } fromRelay)
            return null;

        long fee;
        if (from.Relay == to.Relay)
        {
            fee = Leg(from, to, fromRelay.Wrap);
        }
        else
        {
            if (to.Relay >= fromRelay.Hops.Count)
                return null;
            var hop = fromRelay.Hops[to.Relay];
            if (point(hop.Enter) is not { } enter || point(hop.Exit) is not { } exit || relay(exit.Relay) is not { } exitRelay)
                return null;
            fee = hop.Cost + Leg(from, enter, fromRelay.Wrap) + Leg(exit, to, exitRelay.Wrap);
        }

        if (fee > 1000)
            fee = ((fee - 1000) / 2) + 1000;
        return fee;
    }

    /// <summary>What the game charges for a base fee: /divisor (2 favored, 4 housing), then the bonus percentage.</summary>
    public static long Charge(long? baseFee, int divisor, int multiplierPercent)
        => baseFee is { } fee
            ? fee / Math.Max(1, divisor) * multiplierPercent / 100
            : MissingTerritoryFee * multiplierPercent / 100;

    /// <summary>
    /// Every bonus percentage (1-200) that turns each base fee into the live price it was paired with. 100 is
    /// tried first. Empty when nothing fits or there are no pairs to check against.
    /// </summary>
    public static List<int> FittingMultipliers(IReadOnlyCollection<(long? Base, uint Live, int Divisor)> pairs)
    {
        var result = new List<int>();
        if (pairs.Count == 0)
            return result;

        foreach (var m in Enumerable.Range(100, 101).Concat(Enumerable.Range(1, 99)))
        {
            if (pairs.All(p => Charge(p.Base, p.Divisor, m) == p.Live))
                result.Add(m);
        }

        return result;
    }

    /// <summary>Status sheet ParamEffect of every status that discounts teleport fees (Reduced Rates, Priority Aetheryte Pass).</summary>
    public const byte DiscountParamEffect = 15;

    /// <summary>
    /// The teleport discount the client works out from your status effects (read-only disassembly, client 2026.11.25):
    /// it adds up the live Param of every ParamEffect-15 status in two pots split by Status.IsFcBuff. A non-FC discount
    /// (Priority Aetheryte Pass) wins outright when its pot is not zero; otherwise the FC pot (Reduced Rates I-III:
    /// 20/30/40%) counts if positive. They don't stack. Clamped to 0-100.
    /// </summary>
    public static int DiscountPercent(IEnumerable<FeeDiscount> discounts)
    {
        int other = 0, fc = 0;
        foreach (var d in discounts)
        {
            if (d.IsFcBuff)
                fc += d.Percent;
            else
                other += d.Percent;
        }

        return Math.Clamp(other != 0 ? other : Math.Max(0, fc), 0, 100);
    }

    /// <summary>The bonus percentage a discount turns into: 100 - discount.</summary>
    public static int MultiplierFor(int discountPercent) => 100 - Math.Clamp(discountPercent, 0, 100);

    /// <summary>
    /// Which bonus percentage to price with. The one read from your status effects, when the live prices fit it;
    /// else the live prices' own fit when every fitting percentage prices everything the same; else none (estimates).
    /// </summary>
    public static int? PickMultiplier(IReadOnlyList<int> fits, bool fitsAgree, int? statusMultiplier)
    {
        if (statusMultiplier is { } sm && fits.Contains(sm))
            return sm;
        return fitsAgree && fits.Count > 0 ? fits[0] : null;
    }

    /// <summary>A teleport priced with the formula: 0 for the free destination, half (floored) when favored, then the bonus.</summary>
    public static long Price(long? baseFee, bool free, bool favored, int multiplierPercent)
        => free ? 0 : Charge(baseFee, favored ? 2 : 1, multiplierPercent);
}

/// <summary>An active status that discounts teleport fees; Percent is its live Param.</summary>
public readonly record struct FeeDiscount(uint StatusId, string Name, int Percent, bool IsFcBuff);

/// <summary>The two fee sheets, read once from the client.</summary>
public sealed class FeeMap(IReadOnlyDictionary<uint, TelepoPoint> points, IReadOnlyDictionary<byte, TelepoRelayRow> relays)
{
    public bool IsEmpty => points.Count == 0 || relays.Count == 0;

    public int Territories => points.Count;

    /// <summary>The undiscounted fee between two territories; null when one is missing from the fee map (flat 999).</summary>
    public long? Base(uint from, uint to) =>
        TeleportFee.Base(from, to, t => points.TryGetValue(t, out var p) ? p : null, r => relays.GetValueOrDefault(r));
}

/// <summary>One row of the game's teleport list (attuned, not housing), as the Teleport window would charge it from here.</summary>
public readonly record struct LiveFare(uint AetheryteId, uint TerritoryId, uint Cost, bool Favored, bool Free);

/// <summary>The outcome of checking the fee formula against the live list.</summary>
public readonly record struct FeeCheckResult(bool Exact, int Multiplier, int Checked, int Mismatches);

public static class FeeCheck
{
    /// <summary>
    /// Aetherpath's CostModel.ApplyFeeFormula: price every live row from <paramref name="here"/> with the formula and
    /// find the bonus percentage that reproduces every undiscounted and favored price. Exact only when one does
    /// (the one your status effects imply wins when it fits) and at least one undiscounted price pins it down.
    /// </summary>
    public static FeeCheckResult Check(uint here, IReadOnlyList<LiveFare> live, FeeMap map, int? statusMultiplier)
    {
        if (here == 0 || map.IsEmpty)
            return new(false, statusMultiplier ?? 100, 0, 0);
        var priced = live.Select(e => (Entry: e, Base: map.Base(here, e.TerritoryId))).ToList();
        var pairs = priced.Where(p => !p.Entry.Free).Select(p => (p.Base, p.Entry.Cost, p.Entry.Favored ? 2 : 1)).ToList();
        var fits = pairs.Any(p => p.Item3 == 1) ? TeleportFee.FittingMultipliers(pairs) : [];
        var agree = fits.Count > 0 && priced.All(p =>
            fits.All(m => TeleportFee.Charge(p.Base, 1, m) == TeleportFee.Charge(p.Base, 1, fits[0])
                          && TeleportFee.Charge(p.Base, 2, m) == TeleportFee.Charge(p.Base, 2, fits[0])));
        if (TeleportFee.PickMultiplier(fits, agree, statusMultiplier) is { } multiplier)
            return new(true, multiplier, pairs.Count, 0);
        var expected = statusMultiplier ?? 100;
        return new(false, expected, pairs.Count, pairs.Count(p => TeleportFee.Charge(p.Base, p.Item3, expected) != p.Cost));
    }
}
