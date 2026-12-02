using Microsoft.Data.Sqlite;

namespace ECafe.AlertRelay;

public sealed class AlertOutbox
{
    private readonly string _connection;

    public AlertOutbox(RelaySettings settings)
    {
        if (Path.GetFullPath(settings.DataDirectory) == Path.GetPathRoot(Path.GetFullPath(settings.DataDirectory)))
            throw new InvalidOperationException("Dedicated alert state directory required.");
        if (!Directory.Exists(settings.DataDirectory))
        {
            if (OperatingSystem.IsWindows()) Directory.CreateDirectory(settings.DataDirectory);
            else Directory.CreateDirectory(settings.DataDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        if ((File.GetAttributes(settings.DataDirectory) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidOperationException("Alert state directory must not be a link.");
        if (!OperatingSystem.IsWindows() && File.GetUnixFileMode(settings.DataDirectory) !=
            (UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute))
            throw new InvalidOperationException("Private alert state directory required.");
        var path = Path.Combine(settings.DataDirectory, "alerts.db");
        if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidOperationException("Alert database must not be a link.");
        if (!File.Exists(path))
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.ReadWrite };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using var created = new FileStream(path, options);
        }
        if (!OperatingSystem.IsWindows() && File.GetUnixFileMode(path) != (UnixFileMode.UserRead | UnixFileMode.UserWrite))
            throw new InvalidOperationException("Private alert database required.");
        _connection = new SqliteConnectionStringBuilder { DataSource = path,
            Pooling = false, DefaultTimeout = 1 }.ToString();
        using var db = Open();
        Execute(db, null, """
            PRAGMA journal_mode=WAL;
            PRAGMA synchronous=FULL;
            PRAGMA max_page_count=16384;
            CREATE TABLE IF NOT EXISTS events (id TEXT PRIMARY KEY, expires INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS alerts (
                key TEXT PRIMARY KEY, project TEXT NOT NULL, issue TEXT NOT NULL, level TEXT NOT NULL,
                pending INTEGER NOT NULL, due INTEGER NOT NULL, lease TEXT, lease_until INTEGER NOT NULL DEFAULT 0,
                last_sent INTEGER NOT NULL DEFAULT 0, attempts INTEGER NOT NULL DEFAULT 0,
                dead INTEGER NOT NULL DEFAULT 0, pending_since INTEGER NOT NULL, updated INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS budget (id INTEGER PRIMARY KEY CHECK(id=1), next_send INTEGER NOT NULL);
            INSERT OR IGNORE INTO budget VALUES (1,0);
            """);
    }

    /// <summary>Event ID replay-ni atomik bloklayir; queue boyumur, yalniz ID ve say saxlanir.</summary>
    public EnqueueResult Enqueue(AlertEvent entry, DateTimeOffset now)
    {
        using var db = Open(); using var tx = db.BeginTransaction(deferred: false);
        var time = now.ToUnixTimeSeconds();
        Execute(db, tx, "DELETE FROM events WHERE expires < $now; DELETE FROM alerts WHERE pending=0 AND updated < $old;",
            ("$now", time), ("$old", time - 86400));
        var eventKey = entry.ProjectId + ":" + entry.EventId;
        if (Scalar(db, tx, "SELECT COUNT(*) FROM events WHERE id=$id", ("$id", eventKey)) > 0)
            return EnqueueResult.Duplicate;
        if (Scalar(db, tx, "SELECT COUNT(*) FROM events") >= 10000 ||
            Scalar(db, tx, "SELECT COUNT(*) FROM alerts") >= 1000) return EnqueueResult.Full;
        Execute(db, tx, "INSERT INTO events VALUES($id,$expires)", ("$id", eventKey), ("$expires", time + 86400));
        Execute(db, tx, """
            INSERT INTO alerts(key,project,issue,level,pending,due,pending_since,updated) VALUES($key,$project,$issue,$level,1,$now,$now,$now)
            ON CONFLICT(key) DO UPDATE SET pending=MIN(100000,pending+1),updated=$now,
                pending_since=CASE WHEN pending=0 THEN $now ELSE pending_since END,
                due=CASE WHEN $level='fatal' AND alerts.level<>'fatal' THEN $now ELSE due END,
                level=CASE WHEN $level='fatal' THEN 'fatal' ELSE alerts.level END;
            """, ("$key", entry.ProjectId + ":" + entry.IssueId), ("$project", entry.ProjectId),
            ("$issue", entry.IssueId), ("$level", entry.Level), ("$now", time));
        tx.Commit(); return EnqueueResult.Accepted;
    }

    /// <summary>Atomik lease paralel worker-leri ayirir; umumi chat ucun en cox 10 cehd/deqiqe olur.</summary>
    public Delivery? Claim(DateTimeOffset now)
    {
        using var db = Open(); using var tx = db.BeginTransaction(deferred: false);
        var time = now.ToUnixTimeSeconds();
        if (Scalar(db, tx, "SELECT next_send FROM budget WHERE id=1") > time) return null;
        using var query = Command(db, tx, "SELECT key,project,issue,level,pending FROM alerts WHERE pending>0 AND dead=0 AND due<=$now AND lease_until<=$now ORDER BY due LIMIT 1", ("$now", time));
        Delivery item;
        using (var reader = query.ExecuteReader())
        {
            if (!reader.Read()) return null;
            item = new(reader.GetString(0), Guid.NewGuid().ToString("N"), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetInt32(4));
        }
        Execute(db, tx, "UPDATE alerts SET lease=$lease,lease_until=$until WHERE key=$key; UPDATE budget SET next_send=$next WHERE id=1;",
            ("$lease", item.Lease), ("$until", time + 120), ("$key", item.Key), ("$next", time + 6));
        tx.Commit(); return item;
    }

    /// <summary>Yalniz cari lease tamamlanir; gonderme vaxti gelen yeni hadiseler itmir, 429 butun chati gozledir.</summary>
    public void Complete(Delivery item, SendOutcome result, DateTimeOffset now)
    {
        using var db = Open(); using var tx = db.BeginTransaction(deferred: false);
        var time = now.ToUnixTimeSeconds();
        if (Scalar(db, tx, "SELECT COUNT(*) FROM alerts WHERE key=$key AND lease=$lease", ("$key", item.Key), ("$lease", item.Lease)) == 0) return;
        if (result.Disposition == SendDisposition.Accepted)
            Execute(db, tx, "UPDATE alerts SET pending_since=CASE WHEN pending<=$count THEN 0 ELSE pending_since END,pending=MAX(0,pending-$count),due=$due,last_sent=$now,attempts=0,lease=NULL,lease_until=0,updated=$now WHERE key=$key",
                ("$count", item.Count), ("$due", time + 900), ("$now", time), ("$key", item.Key));
        else
        {
            var attempts = Scalar(db, tx, "SELECT attempts FROM alerts WHERE key=$key", ("$key", item.Key)) + 1;
            var dead = result.Disposition == SendDisposition.PermanentFailure || attempts >= 8;
            var delay = Math.Max(Math.Clamp(result.RetryAfterSeconds, 0, 3600), Math.Min(300, 30 * (1 << (int)Math.Min(attempts - 1, 4))));
            Execute(db, tx, "UPDATE alerts SET attempts=$attempts,dead=$dead,due=$due,lease=NULL,lease_until=0,updated=$now WHERE key=$key",
                ("$attempts", attempts), ("$dead", dead ? 1 : 0), ("$due", time + delay), ("$now", time), ("$key", item.Key));
            if (result.RetryAfterSeconds > 0)
                Execute(db, tx, "UPDATE budget SET next_send=MAX(next_send,$due) WHERE id=1", ("$due", time + Math.Clamp(result.RetryAfterSeconds, 1, 3600)));
        }
        tx.Commit();
    }

    /// <summary>Gonderilemeyen ve ya cox geciken queue ucun xarici monitor 503 alir; ID/sirr qaytarilmir.</summary>
    public bool IsHealthy(DateTimeOffset now)
    {
        using var db = Open();
        return Scalar(db, null, "SELECT COUNT(*) FROM alerts WHERE dead=1 OR (pending>0 AND pending_since<$old)",
            ("$old", now.ToUnixTimeSeconds() - 1800)) == 0;
    }

    /// <summary>Her SQLite baglantisi qisa timeout ve durable yazma ile acilir; app PostgreSQL/Redis-e bagli deyil.</summary>
    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connection); db.Open();
        Execute(db, null, "PRAGMA busy_timeout=750; PRAGMA synchronous=FULL; PRAGMA max_page_count=16384;");
        return db;
    }

    /// <summary>Butun deyisen SQL deyerleri parametrlesdirilir.</summary>
    private static SqliteCommand Command(SqliteConnection db, SqliteTransaction? tx, string sql, params (string Key, object Value)[] values)
    {
        var cmd = db.CreateCommand(); cmd.Transaction = tx; cmd.CommandText = sql;
        foreach (var (key, value) in values) cmd.Parameters.AddWithValue(key, value);
        return cmd;
    }

    /// <summary>Deyisiklik sorqusunu resurslari baglayaraq icra edir.</summary>
    private static void Execute(SqliteConnection db, SqliteTransaction? tx, string sql, params (string Key, object Value)[] values)
    { using var cmd = Command(db, tx, sql, values); cmd.ExecuteNonQuery(); }

    /// <summary>Yalniz say/vaxt kimi skalyar neticeni oxuyur.</summary>
    private static long Scalar(SqliteConnection db, SqliteTransaction? tx, string sql, params (string Key, object Value)[] values)
    { using var cmd = Command(db, tx, sql, values); return Convert.ToInt64(cmd.ExecuteScalar()); }
}
