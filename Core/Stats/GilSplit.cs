namespace MapParty14.Core;

/// <summary>
/// One member's line of the split: <see cref="LootValue"/> is the priced value of the items they obtained,
/// <see cref="Share"/> the equal share of the total, <see cref="Owes"/> = LootValue − Share (positive: they owe the
/// others that much; negative: the others owe them).
/// </summary>
public sealed record SplitRow(string Player, long LootValue, long Share, long Owes);

/// <summary>
/// Split helper (N8). Gil itself is shared out by the game to everyone (you only ever see your own gil line), so this
/// splits the value of the ITEMS people obtained. MPA has no split; every rule here is chosen here.
/// </summary>
public static class GilSplit
{
    /// <summary>
    /// Members are <paramref name="members"/> (deduplicated with <see cref="Players.Same"/>, in the given order), plus,
    /// appended in order of first loot, any recipient who obtained items without being listed. Counted rows: obtained
    /// (not dropped) items other than gil with a recipient; a row marked Mine with no recipient goes to
    /// <paramref name="me"/> when given; rows with no known recipient are skipped. Each row is worth
    /// <paramref name="price"/>(item, HQ) × quantity; a row with no price counts 0 and adds 1 to UnpricedItems (rows,
    /// not units). Share = total ÷ member count, rounded down to whole gil, so the Owes column sums to the remainder
    /// (less than the member count). No members and no loot gives no rows.
    /// </summary>
    public static (IReadOnlyList<SplitRow> Rows, int UnpricedItems) Compute(IEnumerable<LootEntry> sessionLoot, IEnumerable<string> members,
        Func<uint, bool, long?> price, string? me = null)
    {
        var people = new List<string>();
        void Add(string p) { if (!people.Any(x => Players.Same(x, p))) people.Add(p); }
        foreach (var m in members) Add(m);

        var values = new Dictionary<string, long>(StringComparer.Ordinal);
        var unpriced = 0;
        foreach (var l in sessionLoot.Where(l => !l.Dropped && l.ItemId != 1).OrderBy(l => l.Time).ThenBy(l => l.Id))
        {
            var who = l.Recipient ?? (l.Mine ? me : null);
            if (who is null) continue;
            Add(who);
            var key = people.First(x => Players.Same(x, who));
            var p = price(l.ItemId, l.Hq);
            if (p is null) unpriced++;
            values[key] = values.GetValueOrDefault(key) + (p ?? 0) * l.Quantity;
        }

        if (people.Count == 0) return ([], unpriced);
        var total = values.Values.Sum();
        var share = total / people.Count;
        var rows = people.Select(p =>
        {
            var v = values.GetValueOrDefault(p);
            return new SplitRow(p, v, share, v - share);
        }).ToList();
        return (rows, unpriced);
    }
}
