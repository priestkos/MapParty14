using System.Globalization;
using System.Text;

namespace MapParty14.Core;

/// <summary>
/// One line of the loot summary: one item at one quality. <see cref="Dropped"/> is the quantity that was "added to the
/// loot list" (what the party could roll on), <see cref="Obtained"/> the quantity someone obtained (everyone, or only
/// you when the summary was made with mineOnly), <see cref="ObtainedByMe"/> the part of it you obtained.
/// <see cref="UnitPrice"/> is the caller's price for one unit (null when unknown) and <see cref="Value"/> is that price
/// times <see cref="Obtained"/> (null when unpriced).
/// </summary>
public sealed record LootRow(uint ItemId, bool Hq, int Dropped, int Obtained, int ObtainedByMe, long? UnitPrice)
{
    /// <summary>Unit price times the obtained quantity; null when the item has no price.</summary>
    public long? Value => UnitPrice * Obtained;
}

/// <summary>
/// The loot tab (F14): what dropped and what was obtained, per item and quality.
/// Mirrors Map Party Assist's Windows/Summary/LootSummary.cs (one row per item id + HQ flag, Dropped and Obtained
/// columns, optional unit price, a "Copy CSV" text with the same six columns). Deliberate differences: MPA counts every
/// obtained line as "dropped" and only your own lines as "obtained" (and multiplies gil by the party size); here
/// "dropped" is the game's own "added to the loot list" lines, "obtained" is every obtained line with your share in
/// <see cref="LootRow.ObtainedByMe"/>, and gil is left out (it has its own total in the run stats).
/// </summary>
public static class LootStats
{
    /// <summary>
    /// Groups <paramref name="loot"/> by (item id, HQ), leaving gil (item 1) out. Dropped = sum of the quantities of
    /// dropped rows; Obtained = sum of the quantities of the other rows (only rows marked Mine when
    /// <paramref name="mineOnly"/>); ObtainedByMe = the non-dropped rows marked Mine. Groups whose three counts are all 0
    /// are left out. <paramref name="price"/> gives the unit price for (item, HQ), or null when unknown. Ordered by
    /// Obtained descending, then item id, then NQ before HQ.
    /// </summary>
    public static IReadOnlyList<LootRow> Summarise(IEnumerable<LootEntry> loot, Func<uint, bool, long?>? price = null, bool mineOnly = false) =>
        loot.Where(l => l.ItemId != 1)
            .GroupBy(l => (l.ItemId, l.Hq))
            .Select(g =>
            {
                var dropped = g.Where(l => l.Dropped).Sum(l => l.Quantity);
                var obtained = g.Where(l => !l.Dropped && (!mineOnly || l.Mine)).Sum(l => l.Quantity);
                var mine = g.Where(l => !l.Dropped && l.Mine).Sum(l => l.Quantity);
                return new LootRow(g.Key.ItemId, g.Key.Hq, dropped, obtained, mine, price?.Invoke(g.Key.ItemId, g.Key.Hq));
            })
            .Where(r => r.Dropped != 0 || r.Obtained != 0 || r.ObtainedByMe != 0)
            .OrderByDescending(r => r.Obtained).ThenBy(r => r.ItemId).ThenBy(r => r.Hq)
            .ToList();

    /// <summary>
    /// The "Copy CSV" text: header exactly <c>Category,Quality,Name,Dropped,Obtained,Unit Price</c> (MPA's columns),
    /// then one line per row in the given order. Quality is "NQ" or "HQ" (MPA leaves NQ blank; chosen here so the
    /// column never has empty cells). Unit Price is blank when unknown. Fields use <see cref="Export.Field"/>, CRLF line
    /// ends and invariant numbers like the other exports.
    /// </summary>
    public static string Csv(IEnumerable<LootRow> rows, Func<uint, string> category, Func<uint, string> name)
    {
        var sb = new StringBuilder();
        Export.Row(sb, "Category", "Quality", "Name", "Dropped", "Obtained", "Unit Price");
        foreach (var r in rows)
            Export.Row(sb, category(r.ItemId), r.Hq ? "HQ" : "NQ", name(r.ItemId),
                r.Dropped.ToString(CultureInfo.InvariantCulture), r.Obtained.ToString(CultureInfo.InvariantCulture),
                r.UnitPrice is { } p ? p.ToString(CultureInfo.InvariantCulture) : "");
        return sb.ToString();
    }
}
