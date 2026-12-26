using System.Text.Json;

namespace MapParty14.Core;

/// <summary>
/// The probe's output: one JSON object per line (JSONL), each with a kind, a UTC time, the territory and the duty in
/// effect, plus the event's own fields. Pure so the line shape is tested off-game. Writes go to a buffer that the
/// plugin flushes from the framework thread; nothing is written while the probe is off.
/// </summary>
public sealed class ProbeLog : IDisposable
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };
    private readonly List<string> pending = [];
    private readonly Queue<string> recent = new();
    private readonly Dictionary<string, int> counts = [];
    private StreamWriter? writer;
    private readonly object gate = new();

    public const int RecentMax = 60;

    public string? FilePath { get; private set; }
    public bool Recording => writer is not null;
    public IReadOnlyDictionary<string, int> Counts { get { lock (gate) return new Dictionary<string, int>(counts); } }
    public IReadOnlyList<string> Recent { get { lock (gate) return recent.ToArray(); } }
    public int Written { get; private set; }

    public static string Line(string kind, DateTimeOffset utc, uint territory, uint cfc, IReadOnlyDictionary<string, object?> fields)
    {
        var o = new Dictionary<string, object?>(fields.Count + 4)
        {
            ["kind"] = kind,
            ["utc"] = utc.UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            ["territory"] = territory,
            ["cfc"] = cfc,
        };
        foreach (var (k, v) in fields) o.TryAdd(k, v);
        return JsonSerializer.Serialize(o, Options);
    }

    /// <summary>Opens a new file in <paramref name="folder"/> named by the start time. A running recording is closed first.</summary>
    public void Start(string folder, DateTimeOffset now)
    {
        Stop();
        Directory.CreateDirectory(folder);
        FilePath = System.IO.Path.Combine(folder, $"probe-{now.UtcDateTime:yyyyMMdd-HHmmss}.jsonl");
        writer = new StreamWriter(new FileStream(FilePath, FileMode.CreateNew, FileAccess.Write, FileShare.Read), new System.Text.UTF8Encoding(false));
        counts.Clear();
        recent.Clear();
        Written = 0;
    }

    public void Add(string kind, string line)
    {
        lock (gate)
        {
            if (writer is null) return;
            pending.Add(line);
            counts[kind] = counts.GetValueOrDefault(kind) + 1;
            recent.Enqueue(line);
            while (recent.Count > RecentMax) recent.Dequeue();
        }
    }

    /// <summary>Writes buffered lines to disk. Called once per framework tick and on stop.</summary>
    public void Flush()
    {
        lock (gate)
        {
            if (writer is null || pending.Count == 0) return;
            foreach (var l in pending) writer.WriteLine(l);
            Written += pending.Count;
            pending.Clear();
            writer.Flush();
        }
    }

    public void Stop()
    {
        Flush();
        lock (gate)
        {
            writer?.Dispose();
            writer = null;
        }
    }

    public void Dispose() => Stop();
}
