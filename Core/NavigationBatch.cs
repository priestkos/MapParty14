using System.Numerics;

namespace MapParty14.Core;

// Poll on the framework thread. A discarded task never writes into a later route.
public sealed class NavigationBatch : IDisposable
{
    private sealed record Query(MapLinkEntry? From, MapLinkEntry To, Vector3 Start, Vector3 End, bool Simulate);
    private readonly Queue<Query> queue = new();
    private IReadOnlyList<MapLinkEntry>? snapshot;
    private Vector3 origin;
    private uint territory;
    private bool flight;
    private long next, refresh, deadline;
    private CancellationTokenSource? cancel;
    private Task? pending;
    private Query? active;
    public RouteHints Hints { get; private set; } = new();
    public int Revision { get; private set; }
    public bool Busy => pending != null || queue.Count != 0;

    public void Reset()
    {
        if (snapshot is null) return;
        snapshot = null;
        queue.Clear();
        Hints = new();
        Revision++;
        Finish();
    }

    private void Finish()
    {
        pending = null;
        active = null;
        try { cancel?.Cancel(); } catch (AggregateException) { }
        cancel?.Dispose();
        cancel = null;
    }

    public void Dispose() => Reset();

    public void Tick(long now, uint zone, Vector3 pos, IReadOnlyList<MapLinkEntry> links, bool fly,
        Func<MapLinkEntry,float?> height, Func<uint,Vector3,CancellationToken,Task<string>> simulate,
        Func<Vector3,Vector3,bool,CancellationToken,Task<float?>> distance)
    {
        if (zone != territory || snapshot != links || fly != flight || Vector3.DistanceSquared(pos, origin) > 400 || now >= refresh)
        {
            Reset();
            snapshot = links;
            territory = zone;
            origin = pos;
            flight = fly;
            refresh = now + 60000;
            var points = new Dictionary<MapLinkEntry,Vector3>();
            foreach (var l in links.Take(RoutePlanner.ExactLimit))
                if (!l.Cleared && l.TerritoryId != 0 && height(l) is { } y && float.IsFinite(y) && float.IsFinite(l.X) && float.IsFinite(l.Z))
                    points[l] = new(l.X, y, l.Z);
            foreach (var (to, end) in points) queue.Enqueue(new(null, to, pos, end, true));
            var local = points.Where(p => p.Key.TerritoryId == zone).ToArray();
            foreach (var (to, end) in local) queue.Enqueue(new(null, to, pos, end, false));
            foreach (var (from, start) in local)
                foreach (var (to, end) in local)
                    if (from != to) queue.Enqueue(new(from, to, start, end, false));
        }

        if (pending is { } task && active is { } q)
        {
            if (!task.IsCompleted && now < deadline) return;
            if (now < deadline && task.IsCompletedSuccessfully)
            {
                if (task is Task<string> text && Preview.Parse(text.Result) is { } preview)
                {
                    Hints.Previews[q.To] = preview;
                    Revision++;
                }
                if (task is Task<float?> length && length.Result is > 0 and < 100000)
                {
                    Hints.Paths[(q.From,q.To)] = length.Result.Value;
                    Revision++;
                }
            }
            Finish();
        }
        if (now < next || !queue.TryDequeue(out var job)) return;
        next = now + 150;
        deadline = now + 4000;
        cancel = new();
        active = job;
        try
        {
            pending = job.Simulate ? simulate(job.To.TerritoryId, job.End, cancel.Token)
                : distance(job.Start, job.End, fly, cancel.Token);
            _ = pending.ContinueWith(static t => { _ = t.Exception; }, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        }
        catch { Finish(); throw; }
    }
}
