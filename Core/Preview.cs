using System.Text.Json;

namespace MapParty14.Core;

public sealed record Preview(int Seconds, long Gil, string Modes, int Teleports, uint FirstTeleport)
{
    private sealed record Step(string? Mode, string? MetadataId);
    private sealed record Reply(string? Status, double? EstimatedSeconds, decimal? Gil, Step?[]? Steps);

    public static Preview? Parse(string? json)
    {
        if (json is not { Length: > 0 and <= 262144 }) return null;
        try
        {
            var r = JsonSerializer.Deserialize<Reply>(json);
            if (r?.Status == "AtDestination" && r.EstimatedSeconds == 0 && r.Gil == 0) return new(0, 0, "Already here", 0, 0);
            if (r?.Status != "Route" || r.EstimatedSeconds is not (>= 0 and <= 86400) ||
                r.Gil is not (>= 0 and <= 999999999) || r.Gil % 1 != 0 || r.Steps is not { Length: > 0 and <= 128 }) return null;
            var modes = new List<string>();
            foreach (var step in r.Steps)
            {
                if (step?.Mode is not { Length: > 0 and <= 40 } mode || !mode.All(char.IsAsciiLetterOrDigit)) return null;
                modes.Add(mode);
            }
            uint first = 0;
            if (modes[0] == "Teleport") uint.TryParse(r.Steps[0]?.MetadataId?.Split(':')[0], out first);
            return new((int)Math.Round(r.EstimatedSeconds.Value), (long)r.Gil.Value,
                string.Join(" > ", modes), modes.Count(m => m == "Teleport"), first);
        }
        catch (JsonException) { return null; }
    }
}
