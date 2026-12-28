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
    private readonly List<(string Kind, string Line)> pending = [];
    private readonly Queue<string> recent = new();
    private readonly Dictionary<string, int> counts = [];
    private TextWriter? writer;

    public ProbeLog() { }
    internal ProbeLog(TextWriter writer) => this.writer = writer;
    private readonly object gate = new();

    public const int RecentMax = 60;

    public string? FilePath { get; private set; }
    public bool Recording { get { lock (gate) return writer is not null; } }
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
        lock (gate)
        {
            Stop();
            Directory.CreateDirectory(folder);
            var stem = Path.Combine(folder, $"probe-{now.UtcDateTime:yyyyMMdd-HHmmss}");
            FilePath = File.Exists(stem + ".jsonl") ? $"{stem}-{Guid.NewGuid():N}.jsonl" : stem + ".jsonl";
            writer = new StreamWriter(new FileStream(FilePath, FileMode.CreateNew, FileAccess.Write, FileShare.Read), new System.Text.UTF8Encoding(false));
            counts.Clear();
            recent.Clear();
            Written = 0;
        }
    }

    public void Add(string kind, string line)
    {
        lock (gate)
        {
            if (writer is null) return;
            pending.Add((kind, line));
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
            try
            {
                foreach (var entry in pending) writer.WriteLine(entry.Line);
                writer.Flush();
            }
            catch (Exception failure)
            {
                // Counts include queued events for the live view. Drop the unconfirmed batch on failure.
                foreach (var entry in pending)
                    if (--counts[entry.Kind] == 0) counts.Remove(entry.Kind);
                pending.Clear();
                try { Release(); }
                catch (Exception close) { throw new AggregateException(failure, close); }
                throw;
            }
            Written += pending.Count;
            pending.Clear();
        }
    }

    public void Stop()
    {
        lock (gate)
        {
            Flush();
            Release();
        }
    }

    private void Release()
    {
        var closing = writer;
        writer = null;
        closing?.Dispose();
    }

    public void Dispose() => Stop();
}
