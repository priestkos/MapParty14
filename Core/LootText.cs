using System.Globalization;
using System.Text.RegularExpressions;

namespace MapParty14.Core;

/// <summary>
/// Quantity of a loot line ("You obtain 3 &lt;item&gt;.", "X obtains a &lt;item&gt;."). The item itself comes from
/// the line's item link, so only the count is read from text: the number right before the link (English, French,
/// German put it there), or for Japanese the number before 個 after the link. No number means one.
/// Only the English form is seen live (2026-12-21); the others follow Map Party Assist's patterns, unverified.
/// </summary>
public static partial class LootText
{
    [GeneratedRegex(@"(\d[\d,.\u00A0\u202F ]*)\s*$")]
    private static partial Regex TrailingNumber();

    [GeneratedRegex(@"(\d[\d,.]*)\s*個")]
    private static partial Regex JapaneseCount();

    public static int Quantity(string textBeforeLink, string textAfterLink, bool japanese)
    {
        if (japanese)
        {
            var j = JapaneseCount().Match(textAfterLink);
            return j.Success ? ParseCount(j.Groups[1].Value) : 1;
        }
        var m = TrailingNumber().Match(textBeforeLink);
        return m.Success ? ParseCount(m.Groups[1].Value) : 1;
    }

    /// <summary>"3,430" / "3.430" / "3 430" → 3430. Never below 1.</summary>
    public static int ParseCount(string s)
    {
        var digits = new string(s.Where(char.IsAsciiDigit).ToArray());
        return digits.Length > 0 && int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var v) && v > 0 ? v : 1;
    }
}
