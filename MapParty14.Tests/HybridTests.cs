using MapParty14.Core;
using Xunit;

namespace MapParty14.Tests;

public class HybridTests
{
    static readonly MapLinkEntry A = new(0,"A",1,1,10,0,DateTimeOffset.UnixEpoch);
    static readonly MapLinkEntry B = A with { Player="B", X=60 };

    [Fact]
    public void SimulationIsOnlyForFirstLegAndCheapCanStillWalk()
    {
        var hints = new RouteHints();
        hints.Previews[B] = Preview.Parse("""{"Status":"Route","EstimatedSeconds":1.3,"Gil":50,"Steps":[{"Mode":"Teleport","MetadataId":"77"}]}""")!;
        RoutePlan Plan(RouteGoal goal) => RoutePlanner.Plan([B],[],1,0,0,TeleportPrices.None,TravelPace.Default,goal,hints);
        Assert.Equal(50, Plan(RouteGoal.Fastest).Gil);
        Assert.Equal(1, Plan(RouteGoal.Fastest).Seconds);
        Assert.Equal(0, Plan(RouteGoal.Cheapest).Gil);
        Assert.Equal(1, Plan(RouteGoal.Fastest).Teleports);
        var both = RoutePlanner.Plan([A,B],[],1,0,0,TeleportPrices.None,TravelPace.Default,RouteGoal.Cheapest,hints);
        Assert.Equal(0, both.Gil);
    }

    [Theory]
    [InlineData("bad")]
    [InlineData("{}")]
    [InlineData("{\"Status\":\"NoRoute\",\"EstimatedSeconds\":0,\"Gil\":0}")]
    [InlineData("{\"Status\":\"Route\",\"EstimatedSeconds\":-1,\"Gil\":0}")]
    public void BadPreviewsFallBack(string json) => Assert.Null(Preview.Parse(json));

    [Fact]
    public void EqualGilKeepsFasterMeshLeg()
    {
        var hints = new RouteHints();
        hints.Paths[(null,B)] = 120;
        hints.Previews[B] = new(70,0,"Walk",0,0);
        foreach (var goal in Enum.GetValues<RouteGoal>())
            Assert.Equal(20,RoutePlanner.Plan([B],[],1,0,0,TeleportPrices.None,TravelPace.Default,goal,hints).Seconds);
    }

    [Fact]
    public void TimedOutPreviewCannotChangeRoute()
    {
        using var batch = new NavigationBatch();
        var pending = new TaskCompletionSource<string>();
        var links = new[] { B };
        void Tick(long now) => batch.Tick(now,2,default,links,false,_=>1f,(_,_,_)=>pending.Task,(_,_,_,_)=>throw new Exception());
        Tick(0);
        Tick(5000);
        pending.SetResult("""{"Status":"AtDestination","EstimatedSeconds":0,"Gil":0}""");
        Tick(5500);
        Assert.Empty(batch.Hints.Previews);
        Assert.False(batch.Busy);
    }

    [Fact]
    public void FirstStopCanUseNonTeleportAccess()
    {
        var remote = B with { TerritoryId=2 };
        var hints = new RouteHints();
        hints.Previews[remote] = new(70,0,"Walk",0,0);
        var plan = RoutePlanner.Plan([remote],[],1,0,0,TeleportPrices.None,TravelPace.Default,RouteGoal.Fastest,hints);
        Assert.True(plan.Stops[0].Reachable);
        Assert.Equal(70,plan.Seconds);
    }

    [Fact]
    public void AmbiguousHeightSkipsQuery()
    {
        var index = new SpotIndex([new(1,1,10,0,4),new(2,1,10,0,9),new(1,1,60,0,5)]);
        Assert.Null(index.Height(A));
        Assert.Equal(5f, index.Height(B));
        Assert.Null(index.Height(B with { TerritoryId=9 }));
    }

    [Fact]
    public void ChangingZoneCancelsAndDiscardsOldAnswers()
    {
        using var batch = new NavigationBatch();
        var pending = new TaskCompletionSource<string>();
        CancellationToken token = default;
        var links = new[] { A, B };
        void Tick(uint zone) => batch.Tick(100, zone, default, links, false, _ => 2f,
            (_,_,ct) => { token = ct; return pending.Task; }, (_,_,_,_) => Task.FromResult<float?>(44));
        Tick(1);
        var old = token;
        Assert.True(old.CanBeCanceled);
        Tick(2);
        Assert.True(old.IsCancellationRequested);
        Assert.Empty(batch.Hints.Previews);
        Assert.Empty(batch.Hints.Paths);
    }

    [Fact]
    public void FailedSimulationStillUsesLocalMeshOnly()
    {
        using var batch = new NavigationBatch();
        var links = new[] { A, B, B with { TerritoryId=2, X=300 } };
        for (int i=0;i<20;i++) batch.Tick(i*200,1,default,links,true,_=>3f,
            (_,_,_)=>Task.FromException<string>(new InvalidOperationException()),
            (_,_,_,_)=>Task.FromResult<float?>(100));
        Assert.Empty(batch.Hints.Previews);
        Assert.Equal(4,batch.Hints.Paths.Count);
        Assert.All(batch.Hints.Paths.Keys,k=>Assert.Equal(1u,k.To.TerritoryId));
    }

    [Fact]
    public void MeshChangesOrderWithoutChangingStandalone()
    {
        var costs = new RouteHints();
        RoutePlan Plan() => RoutePlanner.Plan([A,B],[],1,0,0,TeleportPrices.None,TravelPace.Default,RouteGoal.Fastest,costs);
        Assert.Equal(A, Plan().Stops[0].Link);
        costs.Paths[(null,A)] = 600;
        costs.Paths[(B,A)] = 120;
        Assert.Equal(B, Plan().Stops[0].Link);
        Assert.Equal(30, Plan().Seconds);
        Assert.Equal(120, Plan().Stops[1].Yalms);
    }
}
