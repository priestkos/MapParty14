using System.Globalization;
using Microsoft.Data.Sqlite;

namespace MapParty14.Core;

/// <summary>
/// The history database (SQLite). One connection, opened by the plugin and disposed with it; every call takes a lock
/// so the window and the framework thread can share it. Times are stored as ISO-8601 UTC text so the file stays
/// readable with any SQLite tool. The schema version lives in user_version; an older file is migrated in place inside
/// one transaction, a newer one is refused untouched.
/// </summary>
public sealed class HistoryStore : IDisposable, ITrackerStore
{
    public const int SchemaVersion = 2;
    private readonly SqliteConnection db;
    private readonly object gate = new();

    public string Path { get; }

    /// <summary>Where the pre-migration copy went, when this load migrated an older file.</summary>
    public string? BackupPath { get; private set; }

    public HistoryStore(string path)
    {
        Path = path;
        db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        db.Open();
        try
        {
            // Refuse a newer file before changing anything in it (WAL mode is a change to the file).
            if (UserVersion > SchemaVersion)
                throw new InvalidOperationException($"History database is schema {UserVersion}, newer than this build ({SchemaVersion}). Not touched.");
            Exec("PRAGMA journal_mode=WAL;");
            Exec("PRAGMA foreign_keys=ON;");
            Migrate();
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    public int UserVersion { get { lock (gate) return Convert.ToInt32(Scalar("PRAGMA user_version;"), CultureInfo.InvariantCulture); } }

    private void Migrate()
    {
        var v = UserVersion;
        if (v > SchemaVersion)
            throw new InvalidOperationException($"History database is schema {v}, newer than this build ({SchemaVersion}). Not touched.");
        if (v == SchemaVersion) return;
        if (v > 0)
        {
            // A consistent copy of the older file before anything in it changes: history.v1.bak.db beside it.
            BackupPath = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Path) ?? ".", $"{System.IO.Path.GetFileNameWithoutExtension(Path)}.v{v}.bak.db");
            if (!File.Exists(BackupPath)) Exec("VACUUM INTO $p;", null, ("$p", BackupPath));
        }
        using var tx = db.BeginTransaction();
        if (v == 0)
        {
            Exec("""
                CREATE TABLE session(
                  id INTEGER PRIMARY KEY, started TEXT NOT NULL, ended TEXT, label TEXT NOT NULL DEFAULT '');
                CREATE TABLE map(
                  id INTEGER PRIMARY KEY, session_id INTEGER NOT NULL REFERENCES session(id),
                  time TEXT NOT NULL, owner TEXT, owner_inferred INTEGER NOT NULL DEFAULT 0,
                  rank INTEGER, rank_inferred INTEGER NOT NULL DEFAULT 0, territory INTEGER NOT NULL,
                  deciphered INTEGER NOT NULL DEFAULT 0, used INTEGER NOT NULL DEFAULT 0, portal INTEGER NOT NULL DEFAULT 0,
                  note TEXT);
                CREATE TABLE run(
                  id INTEGER PRIMARY KEY, map_id INTEGER REFERENCES map(id), session_id INTEGER NOT NULL REFERENCES session(id),
                  cfc INTEGER NOT NULL, started TEXT NOT NULL, ended TEXT, stage INTEGER NOT NULL DEFAULT 1,
                  wiped INTEGER NOT NULL DEFAULT 0, gil INTEGER NOT NULL DEFAULT 0);
                CREATE INDEX map_session ON map(session_id);
                CREATE INDEX run_session ON run(session_id);
                """, tx);
            v = 1;
        }
        if (v == 1)
        {
            Exec("""
                ALTER TABLE session ADD COLUMN character TEXT;
                ALTER TABLE map ADD COLUMN duty_cfc INTEGER;
                ALTER TABLE map ADD COLUMN rank_candidates TEXT;
                ALTER TABLE map ADD COLUMN x REAL;
                ALTER TABLE map ADD COLUMN z REAL;
                ALTER TABLE map ADD COLUMN deleted INTEGER NOT NULL DEFAULT 0;
                ALTER TABLE map ADD COLUMN manual INTEGER NOT NULL DEFAULT 0;
                ALTER TABLE run ADD COLUMN cleared INTEGER NOT NULL DEFAULT 0;
                ALTER TABLE run ADD COLUMN failed INTEGER NOT NULL DEFAULT 0;
                ALTER TABLE run ADD COLUMN owner TEXT;
                CREATE TABLE checkpoint(
                  id INTEGER PRIMARY KEY, run_id INTEGER NOT NULL REFERENCES run(id), time TEXT NOT NULL,
                  stage INTEGER NOT NULL, kind INTEGER NOT NULL, tier INTEGER NOT NULL DEFAULT 0,
                  bnpc INTEGER NOT NULL DEFAULT 0, saved INTEGER NOT NULL DEFAULT 0);
                CREATE TABLE loot(
                  id INTEGER PRIMARY KEY, session_id INTEGER NOT NULL REFERENCES session(id),
                  map_id INTEGER REFERENCES map(id), run_id INTEGER REFERENCES run(id), time TEXT NOT NULL,
                  item INTEGER NOT NULL, hq INTEGER NOT NULL DEFAULT 0, qty INTEGER NOT NULL, recipient TEXT,
                  mine INTEGER NOT NULL DEFAULT 0, dropped INTEGER NOT NULL DEFAULT 0);
                CREATE TABLE maplink(
                  id INTEGER PRIMARY KEY, player TEXT NOT NULL, territory INTEGER NOT NULL, map INTEGER NOT NULL,
                  x REAL NOT NULL, z REAL NOT NULL, time TEXT NOT NULL, cleared INTEGER NOT NULL DEFAULT 0);
                CREATE TABLE member(
                  session_id INTEGER NOT NULL REFERENCES session(id), player TEXT NOT NULL,
                  first_seen TEXT NOT NULL, last_seen TEXT NOT NULL, PRIMARY KEY(session_id, player));
                CREATE INDEX checkpoint_run ON checkpoint(run_id);
                CREATE INDEX loot_session ON loot(session_id);
                CREATE INDEX maplink_time ON maplink(time);
                """, tx);
            v = 2;
        }
        Exec($"PRAGMA user_version={SchemaVersion};", tx);
        tx.Commit();
    }

    // ---- sessions ----

    public long StartSession(DateTimeOffset start, string label = "", string? character = null) =>
        Insert("INSERT INTO session(started, label, character) VALUES($s, $l, $c);", ("$s", T(start)), ("$l", label), ("$c", character));

    public void EndSession(long id, DateTimeOffset end) =>
        Run(() => Exec("UPDATE session SET ended=$e WHERE id=$id;", null, ("$e", T(end)), ("$id", id)));

    public void RenameSession(long id, string label) =>
        Run(() => Exec("UPDATE session SET label=$l WHERE id=$id;", null, ("$l", label), ("$id", id)));

    public List<SessionEntry> Sessions() => Read("SELECT id, started, ended, label, character FROM session ORDER BY id;",
        rd => new SessionEntry(rd.GetInt64(0), P(rd.GetString(1)), rd.IsDBNull(2) ? null : P(rd.GetString(2)), rd.GetString(3), Str(rd, 4)));

    // ---- maps ----

    private const string MapCols = "id, session_id, time, owner, owner_inferred, rank, rank_inferred, territory, deciphered, used, portal, note, duty_cfc, rank_candidates, x, z, deleted, manual";

    public long AddMap(MapEntry m) => Insert("""
        INSERT INTO map(session_id, time, owner, owner_inferred, rank, rank_inferred, territory, deciphered, used, portal, note,
                        duty_cfc, rank_candidates, x, z, deleted, manual)
        VALUES($sid, $t, $o, $oi, $r, $ri, $terr, $d, $u, $p, $n, $c, $rc, $x, $z, $del, $man);
        """, MapArgs(m));

    public void UpdateMap(MapEntry m) => Run(() => Exec("""
        UPDATE map SET owner=$o, owner_inferred=$oi, rank=$r, rank_inferred=$ri, deciphered=$d, used=$u, portal=$p, note=$n,
                       duty_cfc=$c, rank_candidates=$rc, x=$x, z=$z, deleted=$del, manual=$man
        WHERE id=$id;
        """, null, [.. MapArgs(m), ("$id", m.Id)]));

    private static (string, object?)[] MapArgs(MapEntry m) =>
    [
        ("$sid", m.SessionId), ("$t", T(m.Time)), ("$o", m.Owner), ("$oi", m.OwnerInferred), ("$r", m.Rank),
        ("$ri", m.RankInferred), ("$terr", m.TerritoryId), ("$d", m.Deciphered), ("$u", m.Used), ("$p", m.Portal), ("$n", m.Note),
        ("$c", m.DutyCfc), ("$rc", m.RankCandidates), ("$x", m.X), ("$z", m.Z), ("$del", m.Deleted), ("$man", m.Manual),
    ];

    /// <summary>Maps of one session, or all maps when <paramref name="sessionId"/> is null. Deleted maps only on request.</summary>
    public List<MapEntry> Maps(long? sessionId = null, bool includeDeleted = false)
    {
        var where = new List<string>();
        if (sessionId is not null) where.Add("session_id=$sid");
        if (!includeDeleted) where.Add("deleted=0");
        var sql = $"SELECT {MapCols} FROM map{(where.Count > 0 ? " WHERE " + string.Join(" AND ", where) : "")} ORDER BY id;";
        return Read(sql, rd => new MapEntry(
            rd.GetInt64(0), rd.GetInt64(1), P(rd.GetString(2)), Str(rd, 3), rd.GetBoolean(4),
            rd.IsDBNull(5) ? null : (uint)rd.GetInt64(5), rd.GetBoolean(6), (uint)rd.GetInt64(7), rd.GetBoolean(8),
            rd.GetBoolean(9), rd.GetBoolean(10), Str(rd, 11), rd.IsDBNull(12) ? null : (uint)rd.GetInt64(12), Str(rd, 13),
            rd.IsDBNull(14) ? null : (float)rd.GetDouble(14), rd.IsDBNull(15) ? null : (float)rd.GetDouble(15),
            rd.GetBoolean(16), rd.GetBoolean(17)), ("$sid", sessionId));
    }

    // ---- runs ----

    public long AddRun(RunEntry r) => Insert("""
        INSERT INTO run(map_id, session_id, cfc, started, ended, stage, wiped, gil, cleared, failed, owner)
        VALUES($m, $sid, $c, $s, $e, $st, $w, $g, $cl, $f, $o);
        """,
        ("$m", r.MapId), ("$sid", r.SessionId), ("$c", r.ContentFinderConditionId), ("$s", T(r.Start)),
        ("$e", r.End is { } e ? T(e) : null), ("$st", r.StageReached), ("$w", r.Wiped), ("$g", r.Gil),
        ("$cl", r.Cleared), ("$f", r.Failed), ("$o", r.Owner));

    public void UpdateRun(RunEntry r) => Run(() => Exec("""
        UPDATE run SET map_id=$m, ended=$e, stage=$st, wiped=$w, gil=$g, cleared=$cl, failed=$f, owner=$o WHERE id=$id;
        """, null,
        ("$m", r.MapId), ("$e", r.End is { } e ? T(e) : null), ("$st", r.StageReached), ("$w", r.Wiped), ("$g", r.Gil),
        ("$cl", r.Cleared), ("$f", r.Failed), ("$o", r.Owner), ("$id", r.Id)));

    /// <summary>Runs of one session, or all runs when <paramref name="sessionId"/> is null.</summary>
    public List<RunEntry> Runs(long? sessionId = null) => Read(
        "SELECT id, map_id, session_id, cfc, started, ended, stage, wiped, gil, cleared, failed, owner FROM run"
        + (sessionId is null ? "" : " WHERE session_id=$sid") + " ORDER BY id;",
        rd => new RunEntry(
            rd.GetInt64(0), rd.IsDBNull(1) ? null : rd.GetInt64(1), rd.GetInt64(2), (uint)rd.GetInt64(3), P(rd.GetString(4)),
            rd.IsDBNull(5) ? null : P(rd.GetString(5)), rd.GetInt32(6), rd.GetBoolean(7), rd.GetInt64(8),
            rd.GetBoolean(9), rd.GetBoolean(10), Str(rd, 11)), ("$sid", sessionId));

    // ---- checkpoints ----

    public long AddCheckpoint(CheckpointEntry c) => Insert(
        "INSERT INTO checkpoint(run_id, time, stage, kind, tier, bnpc, saved) VALUES($r, $t, $s, $k, $tier, $b, $sv);",
        ("$r", c.RunId), ("$t", T(c.Time)), ("$s", c.Stage), ("$k", (int)c.Kind), ("$tier", (int)c.Tier), ("$b", c.BNpcName), ("$sv", c.Saved));

    public List<CheckpointEntry> Checkpoints(long? runId = null) => Read(
        "SELECT id, run_id, time, stage, kind, tier, bnpc, saved FROM checkpoint" + (runId is null ? "" : " WHERE run_id=$r") + " ORDER BY id;",
        rd => new CheckpointEntry(rd.GetInt64(0), rd.GetInt64(1), P(rd.GetString(2)), rd.GetInt32(3), (CheckpointKind)rd.GetInt32(4),
            (SummonTier)rd.GetInt32(5), (uint)rd.GetInt64(6), rd.GetBoolean(7)), ("$r", runId));

    // ---- loot ----

    public long AddLoot(LootEntry l) => Insert("""
        INSERT INTO loot(session_id, map_id, run_id, time, item, hq, qty, recipient, mine, dropped)
        VALUES($s, $m, $r, $t, $i, $hq, $q, $rc, $mine, $d);
        """,
        ("$s", l.SessionId), ("$m", l.MapId), ("$r", l.RunId), ("$t", T(l.Time)), ("$i", l.ItemId), ("$hq", l.Hq),
        ("$q", l.Quantity), ("$rc", l.Recipient), ("$mine", l.Mine), ("$d", l.Dropped));

    public List<LootEntry> Loot(long? sessionId = null) => Read(
        "SELECT id, session_id, map_id, run_id, time, item, hq, qty, recipient, mine, dropped FROM loot"
        + (sessionId is null ? "" : " WHERE session_id=$s") + " ORDER BY id;",
        rd => new LootEntry(rd.GetInt64(0), rd.GetInt64(1), rd.IsDBNull(2) ? null : rd.GetInt64(2), rd.IsDBNull(3) ? null : rd.GetInt64(3),
            P(rd.GetString(4)), (uint)rd.GetInt64(5), rd.GetBoolean(6), rd.GetInt32(7), Str(rd, 8), rd.GetBoolean(9), rd.GetBoolean(10)),
        ("$s", sessionId));

    // ---- links ----

    public long AddLink(MapLinkEntry l) => Insert(
        "INSERT INTO maplink(player, territory, map, x, z, time, cleared) VALUES($p, $t, $m, $x, $z, $time, $c);",
        ("$p", l.Player), ("$t", l.TerritoryId), ("$m", l.MapId), ("$x", l.X), ("$z", l.Z), ("$time", T(l.Time)), ("$c", l.Cleared));

    public void SetLinkCleared(long id, bool cleared) =>
        Run(() => Exec("UPDATE maplink SET cleared=$c WHERE id=$id;", null, ("$c", cleared), ("$id", id)));

    public List<MapLinkEntry> Links(DateTimeOffset since) => Read(
        "SELECT id, player, territory, map, x, z, time, cleared FROM maplink WHERE time >= $since ORDER BY id;",
        rd => new MapLinkEntry(rd.GetInt64(0), rd.GetString(1), (uint)rd.GetInt64(2), (uint)rd.GetInt64(3), (float)rd.GetDouble(4),
            (float)rd.GetDouble(5), P(rd.GetString(6)), rd.GetBoolean(7)), ("$since", T(since)));

    // ---- members ----

    public void TouchMember(long sessionId, string player, DateTimeOffset seen) => Run(() => Exec("""
        INSERT INTO member(session_id, player, first_seen, last_seen) VALUES($s, $p, $t, $t)
        ON CONFLICT(session_id, player) DO UPDATE SET last_seen=excluded.last_seen;
        """, null, ("$s", sessionId), ("$p", player), ("$t", T(seen))));

    public List<MemberEntry> Members(long? sessionId = null) => Read(
        "SELECT session_id, player, first_seen, last_seen FROM member" + (sessionId is null ? "" : " WHERE session_id=$s") + " ORDER BY first_seen;",
        rd => new MemberEntry(rd.GetInt64(0), rd.GetString(1), P(rd.GetString(2)), P(rd.GetString(3))), ("$s", sessionId));

    /// <summary>The whole history in one read. Deleted maps only on request.</summary>
    public HistoryData LoadAll(bool includeDeleted = false) =>
        new(Sessions(), Maps(null, includeDeleted), Runs(), Checkpoints(), Loot(), Members());

    public (int Sessions, int Maps, int Runs) Counts()
    {
        lock (gate)
            return (
                Convert.ToInt32(Scalar("SELECT count(*) FROM session;"), CultureInfo.InvariantCulture),
                Convert.ToInt32(Scalar("SELECT count(*) FROM map WHERE deleted=0;"), CultureInfo.InvariantCulture),
                Convert.ToInt32(Scalar("SELECT count(*) FROM run;"), CultureInfo.InvariantCulture));
    }

    public void Dispose()
    {
        lock (gate)
        {
            db.Close();
            db.Dispose();
        }
    }

    // ---- helpers ----

    private static string T(DateTimeOffset t) => t.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
    private static DateTimeOffset P(string s) => DateTimeOffset.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
    private static string? Str(SqliteDataReader rd, int i) => rd.IsDBNull(i) ? null : rd.GetString(i);

    private void Run(Action a)
    {
        lock (gate) a();
    }

    private List<T0> Read<T0>(string sql, Func<SqliteDataReader, T0> row, params (string Name, object? Value)[] args)
    {
        lock (gate)
        {
            var list = new List<T0>();
            using var cmd = Cmd(sql, args.Where(a => sql.Contains(a.Name, StringComparison.Ordinal)).ToArray());
            using var rd = cmd.ExecuteReader();
            while (rd.Read()) list.Add(row(rd));
            return list;
        }
    }

    private SqliteCommand Cmd(string sql, params (string Name, object? Value)[] args)
    {
        var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return cmd;
    }

    private void Exec(string sql, SqliteTransaction? tx = null, params (string, object?)[] args)
    {
        using var cmd = Cmd(sql, args);
        cmd.Transaction = tx;
        cmd.ExecuteNonQuery();
    }

    private void Exec(string sql) => Exec(sql, null);

    private object? Scalar(string sql)
    {
        using var cmd = Cmd(sql);
        return cmd.ExecuteScalar();
    }

    private long Insert(string sql, params (string, object?)[] args)
    {
        lock (gate)
        {
            using var cmd = Cmd(sql + " SELECT last_insert_rowid();", args);
            return (long)cmd.ExecuteScalar()!;
        }
    }
}
