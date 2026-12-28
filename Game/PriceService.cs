using System.Globalization;
using Dalamud.Plugin.Services;
using MapParty14.Core;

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
    private readonly PriceCache cache;

    public PriceService(IPluginLog log) => cache = new PriceCache(e => log.Warning(e, "Universalis price fetch failed."));

    public string? LastError => cache.LastError;
    public DateTimeOffset? LastFetch => cache.LastFetch;
    public bool Busy => cache.Busy;
    public Func<uint, bool, long?> ForRegion(string region) => (item, hq) => cache.Price(region, item, hq);
    public bool Fetch(string region, IEnumerable<uint> items) => cache.Fetch(region, items);

    public static string Format(long? price) => price is { } p ? p.ToString("N0", CultureInfo.CurrentCulture) : "–";

    public void Dispose() => cache.Dispose();
}
