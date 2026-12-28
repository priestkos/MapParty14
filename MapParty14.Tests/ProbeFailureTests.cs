using MapParty14.Core;
using Xunit;

namespace MapParty14.Tests;

public class ProbeFailureTests
{
    [Fact]
    public void PartialStartupRetainsOnlyFailedRemoversUntilTheySucceed()
    {
        var subscriptions = new ProbeSubscriptions();
        var calls = new List<string>();
        var failures = new List<Exception>();
        var blocked = true;
        subscriptions.Attach(() => { }, () => calls.Add("first"));
        Assert.Throws<IOException>(() => subscriptions.Attach(() => throw new IOException("add"), () =>
        {
            calls.Add("second");
            if (blocked) throw new IOException("remove");
        }));
        subscriptions.Detach(failures);
        Assert.Single(failures);
        Assert.Equal(["second", "first"], calls);
        blocked = false;
        failures.Clear();
        subscriptions.Detach(failures);
        subscriptions.Detach(failures);
        Assert.Empty(failures);
        Assert.Equal(["second", "first", "second"], calls);
    }

    private sealed class Sink : StreamWriter
    {
        public Sink() : base(Stream.Null) { }
        public int Writes, Flushes, Disposals;
        public int FailAt = int.MaxValue;
        public bool FailFlush, FailDispose;
        public readonly IOException Primary = new("disk full");
        public readonly IOException Secondary = new("close failed");
        public override void WriteLine(string? value)
        {
            if (++Writes >= FailAt) throw Primary;
        }
        public override void Flush()
        {
            Flushes++;
            if (FailFlush) throw Primary;
        }
        protected override void Dispose(bool disposing)
        {
            Disposals++;
            if (FailDispose) throw Secondary;
        }
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public void FailedBatchIsNotCountedOrRetried(bool flush, bool stop, bool closeFails)
    {
        var sink = new Sink();
        var log = new ProbeLog(sink);
        log.Add("good", "first");
        log.Flush();
        sink.FailFlush = flush;
        sink.FailDispose = closeFails;
        if (!flush) sink.FailAt = 3;
        log.Add("bad", "second");
        log.Add("bad", "third");
        var error = Record.Exception(() => { if (stop) log.Stop(); else log.Flush(); });
        Assert.False(log.Recording);
        Assert.Equal(1, log.Written);
        Assert.Equal("good", Assert.Single(log.Counts).Key);
        if (closeFails)
            Assert.Collection(Assert.IsType<AggregateException>(error).InnerExceptions,
                e => Assert.Same(sink.Primary, e), e => Assert.Same(sink.Secondary, e));
        else Assert.Same(sink.Primary, error);
        log.Add("late", "late");
        log.Stop();
        log.Dispose();
        Assert.Equal((3, flush ? 2 : 1, 1), (sink.Writes, sink.Flushes, sink.Disposals));
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            log.Start(dir.FullName, DateTimeOffset.UtcNow);
            log.Add("new", "fresh");
            log.Stop();
            Assert.Equal(["fresh"], File.ReadAllLines(log.FilePath!));
            Assert.Equal(1, log.Written);
            Assert.Equal("new", Assert.Single(log.Counts).Key);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void DisposeFailureStillReleasesRecordingAfterSuccessfulFlush()
    {
        var sink = new Sink { FailDispose = true };
        var log = new ProbeLog(sink);
        log.Add("good", "first");
        Assert.Same(sink.Secondary, Record.Exception(log.Stop));
        Assert.False(log.Recording);
        log.Dispose();
        Assert.Equal((1, 1, 1, 1), (sink.Writes, sink.Flushes, sink.Disposals, log.Written));
    }

    [Fact]
    public void ImmediateRestartKeepsThePreviousFile()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            using var log = new ProbeLog();
            var now = DateTimeOffset.UtcNow;
            log.Start(dir.FullName, now);
            var previous = log.FilePath!;
            log.Add("old", "first");
            log.Stop();
            log.Start(dir.FullName, now);
            log.Add("new", "second");
            log.Stop();
            Assert.Equal(["first"], File.ReadAllLines(previous));
            Assert.Equal(["second"], File.ReadAllLines(log.FilePath!));
        }
        finally { dir.Delete(true); }
    }
}
