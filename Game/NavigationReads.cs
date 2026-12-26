using System.Numerics;
using Dalamud.Plugin;
using MapParty14.Core;

namespace MapParty14.Game;

// MappingTheRealm 2.0.0.0 advertises IPC version 1. Only bind query gates.
internal sealed class NavigationReads(IDalamudPluginInterface pi) : IDisposable
{
    public NavigationBatch Batch { get; } = new();
    public string Status { get; private set; } = "Standalone";
    private long checkAt;
    private bool ready, fly;

    public void Reset()
    {
        ready = false;
        checkAt = 0;
        Batch.Reset();
        Status = "Standalone";
    }

    public void Tick(long now, uint territory, Vector3 position, IReadOnlyList<MapLinkEntry> links, SpotIndex spots)
    {
        try
        {
            if (now >= checkAt)
            {
                checkAt = now + 2000;
                ready = pi.GetIpcSubscriber<int>("MappingTheRealm.ApiVersion").InvokeFunc() == 1
                    && pi.GetIpcSubscriber<bool>("MappingTheRealm.IsReady").InvokeFunc();
                if (!ready)
                {
                    Batch.Reset();
                    Status = "Standalone: MappingTheRealm not ready or incompatible";
                    return;
                }
                fly = pi.GetIpcSubscriber<bool>("MappingTheRealm.CanFly").InvokeFunc()
                    && pi.GetIpcSubscriber<(bool,bool,uint,bool,bool,uint,uint)>("MappingTheRealm.GetMovementPolicy").InvokeFunc().Item4;
            }
            if (!ready) return;
            Batch.Tick(now, territory, position, links, fly, spots.Height, Simulate, Distance);
            Status = Batch.Busy ? "Checking routes" : Batch.Hints.Previews.Count + Batch.Hints.Paths.Count > 0
                ? "MappingTheRealm ready" : "Standalone: no usable previews or paths";
        }
        catch (Exception)
        {
            Reset();
            checkAt = now + 10000;
            Status = "Standalone: MappingTheRealm unavailable";
        }
    }

    private Task<string> Simulate(uint zone, Vector3 target, CancellationToken token) =>
        pi.GetIpcSubscriber<uint,Vector3,CancellationToken,Task<string>>("MappingTheRealm.SimulateRoute").InvokeFunc(zone,target,token);

    private Task<float?> Distance(Vector3 start, Vector3 end, bool flight, CancellationToken token) =>
        pi.GetIpcSubscriber<Vector3,Vector3,bool,CancellationToken,Task<float?>>("MappingTheRealm.GetPathDistance").InvokeFunc(start,end,flight,token);

    public void Dispose() => Batch.Dispose();
}
