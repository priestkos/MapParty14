namespace MapParty14.Core;

/// <summary>
/// Your riding / flying speed, measured from your own movement: one sample per second while mounted, outside loading
/// screens and within one zone. The estimate is the 90th percentile of the last <see cref="Keep"/> samples, so
/// take-offs, landings and turns don't drag it down; it needs <see cref="MinSamples"/> first (about half a minute
/// of riding). Samples under 1 y/s (standing) or over 60 y/s (a position jump) are dropped.
/// </summary>
public sealed class SpeedMeter
{
    public const int Keep = 300;
    public const int MinSamples = 30;

    private readonly List<double> samples = [];

    public int Count => samples.Count;

    public void Add(double yalms, double seconds)
    {
        if (seconds < 0.5 || seconds > 3 || double.IsNaN(yalms))
            return;
        var v = yalms / seconds;
        if (v < 1 || v > 60)
            return;
        samples.Add(v);
        if (samples.Count > Keep)
            samples.RemoveAt(0);
    }

    public double? Estimate => samples.Count < MinSamples ? null : Percentile(samples, 0.9);

    internal static double Percentile(IReadOnlyList<double> values, double q)
    {
        var sorted = values.Order().ToList();
        return sorted[(int)Math.Clamp(Math.Round(q * (sorted.Count - 1)), 0, sorted.Count - 1)];
    }
}

/// <summary>
/// How long your loading screens last: the game's "between areas" state from start to end. The estimate is the
/// median of the last <see cref="Keep"/>; anything under 0.5 s or over 120 s is dropped.
/// </summary>
public sealed class LoadMeter
{
    public const int Keep = 10;

    private readonly List<double> samples = [];

    public int Count => samples.Count;

    public void Add(double seconds)
    {
        if (seconds < 0.5 || seconds > 120)
            return;
        samples.Add(seconds);
        if (samples.Count > Keep)
            samples.RemoveAt(0);
    }

    public double? Estimate => samples.Count == 0 ? null : SpeedMeter.Percentile(samples, 0.5);
}
