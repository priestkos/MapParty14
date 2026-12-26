using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Dalamud.Plugin.Services;

namespace MapParty14.Game;

/// <summary>
/// Market prices from Universalis (decision 8: off by default; nothing is fetched unless the setting is on and you
/// press "Fetch prices"). One request per 100 items to <c>universalis.app/api/v2/{region}/{ids}</c> with listings and
/// sale entries left out, reading <c>averagePriceNQ</c> / <c>averagePriceHQ</c>. What Universalis averages for those
/// two fields is taken from its API, not checked here. Prices are kept 90 minutes. Results land on
/// a thread-safe map the window reads; a failed request is logged and leaves the prices it had.
/// </summary>
public sealed class PriceService : IDisposable
{
    private static readonly TimeSpan Keep = TimeSpan.FromMinutes(90);
    private readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly ConcurrentDictionary<(uint Item, bool Hq), (long Price, DateTimeOffset At)> prices = new();
    private readonly IPluginLog log;
    private int busy;

    public string? LastError { get; private set; }
    public DateTimeOffset? LastFetch { get; private set; }
    public bool Busy => Volatile.Read(ref busy) != 0;

    public PriceService(IPluginLog log)
    {
        this.log = log;
        http.DefaultRequestHeaders.UserAgent.ParseAdd("MapParty14/" + (typeof(PriceService).Assembly.GetName().Version?.ToString() ?? "0"));
    }

    public long? Price(uint item, bool hq) =>
        prices.TryGetValue((item, hq), out var p) && DateTimeOffset.UtcNow - p.At < Keep ? p.Price : null;

    /// <summary>Starts a background fetch for the items not priced in the last 90 minutes. Returns false when one is already running.</summary>
    public bool Fetch(string region, IEnumerable<uint> items)
    {
        var want = items.Where(i => i > 1 && Price(i, false) is null).Distinct().ToList();
        if (want.Count == 0 || region.Length == 0) return false;
        if (Interlocked.Exchange(ref busy, 1) != 0) return false;
        _ = Task.Run(async () =>
        {
            try
            {
                foreach (var chunk in want.Chunk(100))
                {
                    var url = $"https://universalis.app/api/v2/{Uri.EscapeDataString(region)}/{string.Join(',', chunk)}?listings=0&entries=0";
                    using var doc = JsonDocument.Parse(await http.GetStringAsync(url).ConfigureAwait(false));
                    var root = doc.RootElement;
                    if (root.TryGetProperty("items", out var many))
                        foreach (var p in many.EnumerateObject()) Store(p.Value);
                    else Store(root);
                }
                LastFetch = DateTimeOffset.UtcNow;
                LastError = null;
            }
            catch (Exception e)
            {
                LastError = e.Message;
                log.Warning(e, "Universalis price fetch failed.");
            }
            finally { Volatile.Write(ref busy, 0); }
        });
        return true;
    }

    private void Store(JsonElement item)
    {
        if (!item.TryGetProperty("itemID", out var idEl) || !idEl.TryGetUInt32(out var id)) return;
        var now = DateTimeOffset.UtcNow;
        if (item.TryGetProperty("averagePriceNQ", out var nq) && nq.TryGetDouble(out var n) && n > 0)
            prices[(id, false)] = ((long)Math.Round(n, MidpointRounding.AwayFromZero), now);
        if (item.TryGetProperty("averagePriceHQ", out var hq) && hq.TryGetDouble(out var h) && h > 0)
            prices[(id, true)] = ((long)Math.Round(h, MidpointRounding.AwayFromZero), now);
    }

    public static string Format(long? price) => price is { } p ? p.ToString("N0", CultureInfo.CurrentCulture) : "–";

    public void Dispose() => http.Dispose();
}
