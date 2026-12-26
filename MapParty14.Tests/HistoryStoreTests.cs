using MapParty14.Core;
using Microsoft.Data.Sqlite;
using Xunit;

namespace MapParty14.Tests;

public sealed class HistoryStoreTests : IDisposable
{
    private readonly string dir = Path.Combine(Path.GetTempPath(), "mp14-store-" + Guid.NewGuid().ToString("N"));
    private string DbPath => Path.Combine(dir, "history.db");

    public HistoryStoreTests() => Directory.CreateDirectory(dir);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
    }

    [Fact]
    public void NewDatabaseIsAtCurrentSchemaAndEmpty()
    {
        using var s = new HistoryStore(DbPath);
        Assert.Equal(HistoryStore.SchemaVersion, s.UserVersion);
        Assert.Equal((0, 0, 0), s.Counts());
    }

    [Fact]
    public void RowsSurviveReopen()
    {
        var t = new DateTimeOffset(2026, 12, 16, 20, 15, 30, 123, TimeSpan.FromHours(5.5)); // IST in, UTC stored
        long sid, mid, rid;
        using (var s = new HistoryStore(DbPath))
        {
            sid = s.StartSession(t, "Gymnasion night", "Me@Ragnarok");
            mid = s.AddMap(new MapEntry(0, sid, t, "Me@Ragnarok", false, 24, true, 956, true, true, true, "note, with comma"));
            var unknownOwner = s.AddMap(new MapEntry(0, sid, t, null, true, null, false, 956, false, true, false));
            rid = s.AddRun(new RunEntry(0, mid, sid, 909, t, null, 1, false, 0));
            s.UpdateRun(new RunEntry(rid, mid, sid, 909, t, t.AddMinutes(12), 5, false, 31000));
            s.EndSession(sid, t.AddHours(2));
            Assert.Equal(2, unknownOwner);
        }

        using (var s = new HistoryStore(DbPath))
        {
            Assert.Equal((1, 2, 1), s.Counts());
            var session = Assert.Single(s.Sessions());
            Assert.Equal(t, session.Start);
            Assert.Equal(t.AddHours(2), session.End);
            Assert.Equal("Gymnasion night", session.Label);
            Assert.Equal("Me@Ragnarok", session.Character);
            Assert.Equal(2, s.LoadAll().Maps.Count);

            var maps = s.Maps(sid);
            Assert.Equal(2, maps.Count);
            Assert.Equal(new MapEntry(mid, sid, t, "Me@Ragnarok", false, 24, true, 956, true, true, true, "note, with comma"), maps[0]);
            Assert.Null(maps[1].Owner);
            Assert.True(maps[1].OwnerInferred);
            Assert.Null(maps[1].Rank);

            var run = Assert.Single(s.Runs());
            Assert.Equal(5, run.StageReached);
            Assert.True(run.ReachedFinal);
            Assert.Equal(31000, run.Gil);
            Assert.Equal(t.AddMinutes(12), run.End);

            var sum = RunStats.Summarise(s.Maps(), s.Runs());
            Assert.Equal(new Rate(1, 2), sum.All.PortalRate);
            Assert.Equal(new Rate(1, 1), sum.All.FinalRate);
        }
    }

    [Fact]
    public void UpdateMapChangesOnlyThatMap()
    {
        using var s = new HistoryStore(DbPath);
        var sid = s.StartSession(DateTimeOffset.UnixEpoch);
        var a = s.AddMap(new MapEntry(0, sid, DateTimeOffset.UnixEpoch, null, false, null, false, 1, false, true, false));
        var b = s.AddMap(new MapEntry(0, sid, DateTimeOffset.UnixEpoch, null, false, null, false, 1, false, true, false));
        s.UpdateMap(new MapEntry(a, sid, DateTimeOffset.UnixEpoch, "Fixed Owner", false, 14, false, 1, false, true, true));
        var maps = s.Maps();
        Assert.Equal("Fixed Owner", maps.Single(m => m.Id == a).Owner);
        Assert.True(maps.Single(m => m.Id == a).IsThief);
        Assert.Null(maps.Single(m => m.Id == b).Owner);
    }

    [Fact]
    public void NewerSchemaIsRefusedAndLeftAlone()
    {
        using (var c = new SqliteConnection($"Data Source={DbPath};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "CREATE TABLE keep(x); PRAGMA user_version=99;";
            cmd.ExecuteNonQuery();
        }
        var e = Assert.Throws<InvalidOperationException>(() => new HistoryStore(DbPath));
        Assert.Contains("99", e.Message);
        using var c2 = new SqliteConnection($"Data Source={DbPath};Pooling=False");
        c2.Open();
        using var q = c2.CreateCommand();
        q.CommandText = "SELECT count(*) FROM sqlite_master WHERE name='map';";
        Assert.Equal(0L, (long)q.ExecuteScalar()!);
    }

    [Fact]
    public void SchemaOneFileIsMigratedInPlaceAndKeepsItsRows()
    {
        // A file exactly as milestone 0 (schema 1) created it, with one session, map and run.
        using (var c = new SqliteConnection($"Data Source={DbPath};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE session(id INTEGER PRIMARY KEY, started TEXT NOT NULL, ended TEXT, label TEXT NOT NULL DEFAULT '');
                CREATE TABLE map(id INTEGER PRIMARY KEY, session_id INTEGER NOT NULL REFERENCES session(id), time TEXT NOT NULL, owner TEXT,
                  owner_inferred INTEGER NOT NULL DEFAULT 0, rank INTEGER, rank_inferred INTEGER NOT NULL DEFAULT 0, territory INTEGER NOT NULL,
                  deciphered INTEGER NOT NULL DEFAULT 0, used INTEGER NOT NULL DEFAULT 0, portal INTEGER NOT NULL DEFAULT 0, note TEXT);
                CREATE TABLE run(id INTEGER PRIMARY KEY, map_id INTEGER REFERENCES map(id), session_id INTEGER NOT NULL REFERENCES session(id),
                  cfc INTEGER NOT NULL, started TEXT NOT NULL, ended TEXT, stage INTEGER NOT NULL DEFAULT 1, wiped INTEGER NOT NULL DEFAULT 0,
                  gil INTEGER NOT NULL DEFAULT 0);
                CREATE INDEX map_session ON map(session_id);
                CREATE INDEX run_session ON run(session_id);
                INSERT INTO session(started, label) VALUES('2026-12-16T15:00:00.0000000Z', 'old');
                INSERT INTO map(session_id, time, owner, rank, territory, used, portal) VALUES(1, '2026-12-16T15:01:00.0000000Z', 'Me@W', 24, 961, 1, 1);
                INSERT INTO run(map_id, session_id, cfc, started, stage, gil) VALUES(1, 1, 909, '2026-12-16T15:02:00.0000000Z', 5, 9000);
                PRAGMA user_version=1;
                """;
            cmd.ExecuteNonQuery();
        }
        using var s = new HistoryStore(DbPath);
        Assert.Equal(2, s.UserVersion);
        Assert.Equal((1, 1, 1), s.Counts());
        // The schema-1 file was copied first and the copy is untouched.
        Assert.Equal(Path.Combine(dir, "history.v1.bak.db"), s.BackupPath);
        using (var b = new SqliteConnection($"Data Source={s.BackupPath};Pooling=False;Mode=ReadOnly"))
        {
            b.Open();
            using var q = b.CreateCommand();
            q.CommandText = "PRAGMA user_version;";
            Assert.Equal(1L, (long)q.ExecuteScalar()!);
            q.CommandText = "SELECT count(*) FROM map;";
            Assert.Equal(1L, (long)q.ExecuteScalar()!);
        }
        var m = s.Maps().Single();
        Assert.Equal(("Me@W", 24u, true, false, false), (m.Owner!, m.Rank!.Value, m.Portal, m.Deleted, m.Manual));
        var r = s.Runs().Single();
        Assert.Equal((5, 9000L, false, false), (r.StageReached, r.Gil, r.Cleared, r.Failed));
        // The new tables work on the migrated file.
        s.AddCheckpoint(new CheckpointEntry(0, r.Id, DateTimeOffset.UnixEpoch, 1, CheckpointKind.Summon, SummonTier.Elder, 12021, true));
        s.AddLoot(new LootEntry(0, 1, m.Id, r.Id, DateTimeOffset.UnixEpoch, 1, false, 3000, "Me@W", true));
        s.TouchMember(1, "A@W", DateTimeOffset.UnixEpoch);
        s.TouchMember(1, "A@W", DateTimeOffset.UnixEpoch.AddHours(1));
        Assert.Equal(SummonTier.Elder, s.Checkpoints(r.Id).Single().Tier);
        Assert.Equal(3000, s.Loot().Single().Quantity);
        var mem = s.Members(1).Single();
        Assert.Equal(DateTimeOffset.UnixEpoch.AddHours(1), mem.LastSeen);
    }

    [Fact]
    public void ForeignKeysRejectAMapForAMissingSession()
    {
        using var s = new HistoryStore(DbPath);
        Assert.Throws<SqliteException>(() => s.AddMap(new MapEntry(0, 42, DateTimeOffset.UnixEpoch, null, false, null, false, 1, false, true, false)));
    }
}
