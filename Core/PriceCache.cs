using System.Collections.Concurrent;
using System.Text.Json;

namespace MapParty14.Core;

internal sealed class PriceCache : IDisposable
{
    private static readonly TimeSpan Keep = TimeSpan.FromMinutes(90);
    private readonly HttpClient http;
    private readonly ConcurrentDictionary<(string Region, uint Item, bool Hq), (long Price, DateTimeOffset At)> prices = new();
    private readonly Action<Exception> report;
    private int busy;

    public string? LastError { get; private set; }
    public DateTimeOffset? LastFetch { get; private set; }
    public bool Busy => Volatile.Read(ref busy) != 0;

    public PriceCache(Action<Exception> report, HttpMessageHandler? handler = null)
    {
        this.report = report;
        http = handler is null ? new HttpClient() : new HttpClient(handler);
        // Offline v2 fixtures (PriceCacheTests): 4,966 bytes single, 498,173 for 100 items.
        // 1 MiB gives just over 2x headroom. Keep buffered reads so even unsized bodies are capped.
        http.MaxResponseContentBufferSize = 1024 * 1024;
        http.Timeout = TimeSpan.FromSeconds(20);
        http.DefaultRequestHeaders.UserAgent.ParseAdd("MapParty14/" + (typeof(PriceCache).Assembly.GetName().Version?.ToString() ?? "0"));
    }

    public long? Price(string region, uint item, bool hq) =>
        prices.TryGetValue((region, item, hq), out var p) && DateTimeOffset.UtcNow - p.At < Keep ? p.Price : null;

    /// <summary>Starts a background fetch for the items not priced in the last 90 minutes. Returns false when one is already running.</summary>
    public bool Fetch(string region, IEnumerable<uint> items)
    {
        var want = items.Where(i => i > 1 && Price(region, i, false) is null).Distinct().ToList();
        if (want.Count == 0 || region.Length == 0) return false;
        if (Interlocked.Exchange(ref busy, 1) != 0) return false;
        _ = Task.Run(async () =>
        {
            try
            {
                foreach (var chunk in want.Chunk(100))
                {
                    var url = $"https://universalis.app/api/v2/{Uri.EscapeDataString(region)}/{string.Join(',', chunk)}?listings=0&entries=0";
                    var bytes = await http.GetByteArrayAsync(url).ConfigureAwait(false);
                    StoreBatch(region, bytes, chunk);
                }
                LastFetch = DateTimeOffset.UtcNow;
                LastError = null;
            }
            catch (Exception e)
            {
                LastError = e.Message;
                report(e);
            }
            finally { Volatile.Write(ref busy, 0); }
        });
        return true;
    }

    private void StoreBatch(string region, byte[] bytes, uint[] requested)
    {
        using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { AllowDuplicateProperties = false });
        var root = doc.RootElement;
        var pending = new Dictionary<(uint Item, bool Hq), long>();
        if (root.TryGetProperty("items", out var many))
        {
            // Universalis can leave unresolved items out of the result.
            foreach (var entry in many.EnumerateObject())
                ReadItem(entry.Value, entry.Name);
        }
        else if (requested.Length == 1) ReadItem(root, null);
        else throw new JsonException("Expected a Universalis item batch.");

        var now = DateTimeOffset.UtcNow;
        foreach (var (key, price) in pending) prices[(region, key.Item, key.Hq)] = (price, now);

        void ReadItem(JsonElement item, string? key)
        {
            if (!item.TryGetProperty("itemID", out var value) || !value.TryGetUInt32(out var id) ||
                !requested.Contains(id) || (key != null && key != id.ToString(System.Globalization.CultureInfo.InvariantCulture)))
                throw new JsonException("Invalid Universalis item ID.");
            var nq = ReadPrice(item, "averagePriceNQ");
            var hq = ReadPrice(item, "averagePriceHQ");
            if (nq is null && hq is null) throw new JsonException("Missing Universalis average prices.");
            if (nq is > 0) pending.Add((id, false), nq.Value);
            if (hq is > 0) pending.Add((id, true), hq.Value);
        }
    }

    private static long? ReadPrice(JsonElement item, string field)
    {
        if (!item.TryGetProperty(field, out var price)) return null;
        if (price.ValueKind != JsonValueKind.Number || !price.TryGetDouble(out var n) || !double.IsFinite(n) || n < 0)
            throw new JsonException("Invalid Universalis average price.");
        return checked((long)Math.Round(n, MidpointRounding.AwayFromZero));
    }

    public void Dispose() => http.Dispose();
}
