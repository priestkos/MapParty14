namespace MapParty14.Core;

/// <summary>
/// The lines MapParty14 may post, and how they are built. It posts only on a button press (F7 "announce a link",
/// N3 "post my map") and only to party chat, with a fixed "/p" prefix in front of a line built here. The family's
/// guard applies: one line, at most 400 characters, no line break, not starting with "/"; a line that fails is
/// dropped, never edited. The plugin also runs the game's own sanitiser on the line and drops it when that changes it.
/// </summary>
public static class ChatLines
{
    /// <summary>Map Party Assist's default announce message: the game expands &lt;flag&gt; to the map flag you just set.</summary>
    public const string DefaultAnnounce = "<flag>";

    /// <summary>Default for "post my map".</summary>
    public const string DefaultMyMap = "My map: <flag>";

    public const int MaxLength = 400;

    public static bool IsSendable(string line) =>
        line.Length is > 0 and <= MaxLength && line.IndexOfAny(['\r', '\n']) < 0 && !line.StartsWith('/') && line.Trim().Length > 0;

    /// <summary>
    /// Fills Map Party Assist's placeholders in a template: &lt;name&gt; (first and last name), &lt;firstname&gt;,
    /// &lt;fullname&gt; (name with home world, as MPA). &lt;flag&gt; is left for the game. A blank template falls back to
    /// <paramref name="fallback"/>, so a line never goes out empty. Values are names the plugin read from the party,
    /// so they cannot add a placeholder of their own (they hold no angle brackets).
    /// </summary>
    public static string Fill(string? template, string fallback, string? playerKey)
    {
        var t = string.IsNullOrWhiteSpace(template) ? fallback : template.Trim();
        if (playerKey is null) return t.Replace("<name>", "").Replace("<firstname>", "").Replace("<fullname>", "").Trim();
        var name = Players.Name(playerKey).Replace("<", "").Replace(">", "");
        var world = Players.World(playerKey).Replace("<", "").Replace(">", "");
        var first = name.Split(' ', 2)[0];
        return t.Replace("<fullname>", world.Length > 0 ? $"{name}@{world}" : name)
                .Replace("<firstname>", first)
                .Replace("<name>", name);
    }

    /// <summary>The party command for a line, or null when the line may not be sent.</summary>
    public static string? PartyCommand(string line) => IsSendable(line) ? "/p " + line : null;
}

/// <summary>
/// One outgoing line at a time, at least <see cref="MinSpacingMs"/> apart (the family's 2 s floor), at most
/// <see cref="MaxPending"/> waiting; a press while it is full is refused rather than queued, so a burst of clicks
/// never turns into a burst of chat. Pure: the plugin's framework tick asks <see cref="Due"/> and sends what it returns.
/// </summary>
public sealed class Outbox
{
    public const int MinSpacingMs = 2000;
    public const int MaxPending = 3;
    private readonly Queue<string> pending = new();
    private long lastSent = long.MinValue / 2;

    public int Count => pending.Count;

    public bool Enqueue(string command)
    {
        if (pending.Count >= MaxPending) return false;
        pending.Enqueue(command);
        return true;
    }

    /// <summary>The next line when the spacing allows, else null. A returned line counts as sent at <paramref name="nowMs"/>.</summary>
    public string? Due(long nowMs)
    {
        if (pending.Count == 0 || nowMs - lastSent < MinSpacingMs) return null;
        lastSent = nowMs;
        return pending.Dequeue();
    }

    public void Clear() => pending.Clear();
}
