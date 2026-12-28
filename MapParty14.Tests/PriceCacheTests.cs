using System.Net;
using System.Text;
using System.Text.Json;
using MapParty14.Core;
using Xunit;

namespace MapParty14.Tests;

public class PriceCacheTests
{
    // Offline Universalis v2 examples: no listings/sales; 80 world timestamps and three stack histograms.
    private static string Fixture(int count)
    {
        var worlds = Enumerable.Range(1000, 80).ToDictionary(i => i, _ => 1798400000000L);
        var stacks = Enumerable.Range(1, 99).ToDictionary(i => i, _ => 123);
        var ids = Enumerable.Range(31000, count).ToArray();
        var items = ids.ToDictionary(id => id, id => new
        {
            itemID = id, regionName = "North-America", lastUploadTime = 1798400000000L,
            listings = Array.Empty<int>(), recentHistory = Array.Empty<int>(), worldUploadTimes = worlds,
            averagePrice = 23456.78, averagePriceNQ = 12345.5, averagePriceHQ = 35789.12,
            currentAveragePrice = 22222.22, currentAveragePriceNQ = 12345.67, currentAveragePriceHQ = 34567.89,
            minPrice = 11111, minPriceNQ = 11111, minPriceHQ = 22222,
            maxPrice = 99999, maxPriceNQ = 88888, maxPriceHQ = 99999,
            regularSaleVelocity = 15.2, nqSaleVelocity = 10.1, hqSaleVelocity = 5.1,
            stackSizeHistogram = stacks, stackSizeHistogramNQ = stacks, stackSizeHistogramHQ = stacks,
            listingsCount = 1234, recentHistoryCount = 999, unitsForSale = 65432, unitsSold = 56789,
        });
        return count == 1 ? JsonSerializer.Serialize(items[31000]) :
            JsonSerializer.Serialize(new { itemIDs = ids, items, unresolvedItems = Array.Empty<int>(), regionName = "North-America" });
    }

    private sealed class Handler(params HttpContent[] replies) : HttpMessageHandler
    {
        public readonly List<Uri> Requests = [];
        public Task ReplyGate { get; init; } = Task.CompletedTask;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests.Add(request.RequestUri!);
            await ReplyGate.WaitAsync(token);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = replies[Requests.Count - 1] };
        }
    }

    private static async Task Fetch(PriceCache cache, params uint[] ids)
    {
        Assert.True(cache.Fetch("North-America", ids));
        await WaitForIdle(cache);
    }

    [Fact]
    public async Task FreshPricesDoNotSuppressAnotherRegion()
    {
        var reply = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new Handler(new StringContent(Fixture(1)),
            new StringContent("""{"itemID":31000,"averagePriceNQ":77}""")) { ReplyGate = reply.Task };
        using var cache = new PriceCache(_ => { }, handler);
        Assert.True(cache.Fetch("North-America", [31000]));
        Assert.Null(cache.Price("Chaos", 31000, false));
        Assert.False(cache.Fetch("Chaos", [31000])); // Still busy when the home DC changes.
        reply.SetResult();
        await WaitForIdle(cache);
        Assert.Null(cache.LastError);
        Assert.Null(cache.Price("Chaos", 31000, false));
        Assert.Null(cache.Price("Chaos", 31000, true));
        Assert.Null(cache.Price("", 31000, false));
        Assert.True(cache.Fetch("Chaos", [31000]));
        await WaitForIdle(cache);
        Assert.Null(cache.LastError);
        Assert.Equal("/api/v2/Chaos/31000", handler.Requests[1].AbsolutePath);
        Assert.Equal(77, cache.Price("Chaos", 31000, false));
        Assert.Null(cache.Price("Chaos", 31000, true));
        Assert.Equal(12346, cache.Price("North-America", 31000, false));
        Assert.Equal(35789, cache.Price("North-America", 31000, true));
        Assert.False(cache.Fetch("Chaos", [31000]));
        Assert.False(cache.Fetch("North-America", [31000]));
    }

    private static async Task WaitForIdle(PriceCache cache)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (cache.Busy) await Task.Delay(1, timeout.Token);
    }

    [Theory]
    [InlineData(1, 4966)]
    [InlineData(100, 498173)]
    public async Task OfflineResponses(int count, int bytes)
    {
        var json = Fixture(count);
        Assert.Equal(bytes, Encoding.UTF8.GetByteCount(json));
        var handler = new Handler(new StringContent(json));
        using var cache = new PriceCache(_ => { }, handler);
        var ids = Enumerable.Range(31000, count).Select(i => (uint)i).ToArray();
        await Fetch(cache, ids);
        Assert.Null(cache.LastError);
        Assert.NotNull(cache.LastFetch);
        Assert.All(ids, id => { Assert.Equal(12346, cache.Price("North-America", id, false)); Assert.Equal(35789, cache.Price("North-America", id, true)); });
        Assert.False(cache.Fetch("North-America", ids));
        Assert.Single(handler.Requests);
    }

    [Theory]
    [InlineData(true, 1048576)]
    [InlineData(false, 1048576)]
    [InlineData(true, 1048577)]
    [InlineData(false, 1048577)]
    public async Task EnforcesByteLimit(bool declared, int bytes)
    {
        const string json = """{"itemID":42,"averagePriceNQ":77,"note":"魚"}""";
        var data = Encoding.UTF8.GetBytes(json + new string(' ', bytes - Encoding.UTF8.GetByteCount(json)));
        Assert.Equal(bytes, data.Length);
        HttpContent body = declared ? new ByteArrayContent(data) : new StreamContent(new Unseekable(data));
        Assert.Equal(declared, body.Headers.ContentLength.HasValue);
        var errors = new List<Exception>();
        using var cache = new PriceCache(errors.Add, new Handler(body, new StringContent(json)));
        await Fetch(cache, 42);
        if (bytes > 1048576)
        {
            Assert.IsAssignableFrom<HttpRequestException>(Assert.Single(errors));
            Assert.NotNull(cache.LastError);
            Assert.Null(cache.LastFetch);
            Assert.Null(cache.Price("North-America", 42, false));
            await Fetch(cache, 42);
        }
        Assert.Null(cache.LastError);
        Assert.Equal(77, cache.Price("North-America", 42, false));
    }

    private sealed class Unseekable(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;
    }

    [Theory]
    [InlineData("{")]
    [InlineData("""{"items":{"42":{"itemID":42,"averagePriceNQ":9},"43":{"itemID":43}}}""")]
    [InlineData("""{"items":{"42":{"itemID":42,"averagePriceNQ":9223372036854775808}}}""")]
    [InlineData("""{"items":[]}""")]
    [InlineData("""{"items":{"42":{"itemID":42,"averagePriceHQ":88},"43":{"itemID":43,"averagePriceNQ":11,"averagePriceHQ":"bad"}}}""")]
    [InlineData("""{"items":{"42":{"itemID":42,"averagePriceHQ":88},"43":{"averagePriceNQ":11}}}""")]
    [InlineData("""{"items":{"42":{"itemID":43,"averagePriceNQ":99}}}""")]
    [InlineData("""{"items":{"44":{"itemID":44,"averagePriceNQ":99}}}""")]
    [InlineData("""{"items":{"42":{"itemID":42,"averagePriceNQ":1e400}}}""")]
    [InlineData("""{"items":{"42":{"itemID":42,"averagePriceNQ":-1}}}""")]
    [InlineData("""{"items":{"42":{"itemID":42,"averagePriceNQ":1,"averagePriceNQ":2}}}""")]
    public async Task FailedBatchPreservesPriorPricesAndCanRetry(string bad)
    {
        var errors = new List<Exception>();
        using var cache = new PriceCache(errors.Add, new Handler(
            new StringContent("""{"itemID":42,"averagePriceHQ":22,"averagePriceNQ":0}"""),
            new StringContent(bad),
            new StringContent("""{"items":{"42":{"itemID":42,"averagePriceNQ":9},"43":{"itemID":43,"averagePriceNQ":10}}}""")));
        await Fetch(cache, 42);
        var last = cache.LastFetch;
        Assert.NotNull(last);
        await Fetch(cache, 42, 43);
        Assert.Single(errors);
        Assert.NotNull(cache.LastError);
        Assert.Equal(last, cache.LastFetch);
        Assert.Equal(22, cache.Price("North-America", 42, true));
        Assert.Null(cache.Price("North-America", 42, false));
        Assert.Null(cache.Price("North-America", 43, false));
        Assert.Null(cache.Price("North-America", 44, false));
        await Fetch(cache, 42, 43);
        Assert.Null(cache.LastError);
        Assert.Equal(9, cache.Price("North-America", 42, false));
        Assert.Equal(10, cache.Price("North-America", 43, false));
    }

    [Fact]
    public async Task OnlyFailingChunkIsDiscarded()
    {
        var handler = new Handler(new StringContent(Fixture(100)),
            new StringContent("""{"itemID":31100,"averagePriceNQ":12,"averagePriceHQ":null}"""));
        using var cache = new PriceCache(_ => { }, handler);
        await Fetch(cache, Enumerable.Range(31000, 101).Select(i => (uint)i).ToArray());
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal("https://universalis.app/api/v2/North-America/31100?listings=0&entries=0", handler.Requests[1].AbsoluteUri);
        Assert.NotNull(cache.LastError);
        Assert.Equal(12346, cache.Price("North-America", 31099, false));
        Assert.Null(cache.Price("North-America", 31100, false));
    }
}
