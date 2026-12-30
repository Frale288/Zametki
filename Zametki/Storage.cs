using Microsoft.Data.Sqlite;

namespace Zametki;

public record Entry
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Body { get; init; } = "";
    public string Title { get; init; } = "";
    public bool Note { get; init; }
    public string Folder { get; init; } = "";
    public string Tags { get; init; } = "";
    public string Color { get; init; } = "";
    public bool Pin { get; init; }
    public bool Star { get; init; }
    public bool Archive { get; init; }
    public bool Trash { get; init; }
    public string? Converted { get; init; }
    public long Created { get; init; } = DateTime.UtcNow.Ticks;
    public long Edited { get; init; } = DateTime.UtcNow.Ticks;
    public long Opened { get; init; }
    public int Visits { get; init; }
    public int Caret { get; init; }
    public int Selection { get; init; }
    public double Scroll { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public bool Empty => string.IsNullOrWhiteSpace(Body) && string.IsNullOrWhiteSpace(Title);
    [System.Text.Json.Serialization.JsonIgnore] public DateTime Date => new DateTime(Created, DateTimeKind.Utc).ToLocalTime();
    public string[] TagList() => Tags.Split(new[] { ',', ';', ' ', '#' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    public string Heading() => Title.Trim().Length > 0 ? Title.Trim() : First(Body);
    public static string First(string text)
    {
        var line = text.AsSpan().TrimStart().TrimStart('#').TrimStart();
        int n = line.IndexOfAny('\n', '\r');
        string s = line[..Math.Min(n < 0 ? line.Length : n, 120)].ToString();
        if (s.StartsWith("!["))
        {
            var caption = Assets.Replace(text, "").Trim();
            if (caption.Length > 0 && !caption.StartsWith("![")) return First(caption);
            return "Изображение";
        }
        return s;
    }
    public static readonly Regex Assets = new(@"!\[([^\]\r\n]*)\]\(asset:([a-f0-9]{32,64})\)", RegexOptions.Compiled);
    public static readonly Regex Links = new(@"https?://[^\s<>\)\]]+", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    public string Plain() => Assets.Replace(Body, "📷 $1");
}

public sealed partial class Store : IDisposable
{
    public readonly string Home;
    public string FilePath => Path.Combine(Home, "library.db");
    SqliteConnection db = null!;
    public readonly SearchIndex Index = new();
    public Entry? Draft;
    public Store(string home) { Home = home; }
    static SqliteConnection Connect(string path, bool read = false)
    {
        var c = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Pooling = false,
            Mode = read ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWriteCreate,
            DefaultTimeout = 4
        }.ToString());
        c.Open(); return c;
    }
    SqliteCommand Cmd(string sql, params object?[] values)
    {
        var cmd = db.CreateCommand(); cmd.Transaction = tx; cmd.CommandText = sql;
        for (int i = 0; i < values.Length; i++) cmd.Parameters.AddWithValue("@p" + i, values[i] ?? DBNull.Value);
        return cmd;
    }
    void Exec(string sql, params object?[] values) { using var c = Cmd(sql, values); c.ExecuteNonQuery(); }
    SqliteTransaction? tx;
    void Atomic(Action action)
    {
        using var t = db.BeginTransaction(); tx = t;
        try { action(); t.Commit(); } finally { tx = null; }
    }
    public void Open()
    {
        Directory.CreateDirectory(Home);
        db = Connect(FilePath);
        Exec("""
          PRAGMA journal_mode=WAL;
          PRAGMA synchronous=FULL;
          PRAGMA trusted_schema=OFF;
          CREATE TABLE IF NOT EXISTS items(id TEXT PRIMARY KEY, payload TEXT NOT NULL);
          CREATE TABLE IF NOT EXISTS history(id TEXT,stamp INTEGER,payload TEXT NOT NULL);
          CREATE INDEX IF NOT EXISTS versions ON history(id,stamp);
          CREATE TABLE IF NOT EXISTS draft(slot INTEGER PRIMARY KEY,payload TEXT NOT NULL);
          CREATE TABLE IF NOT EXISTS assets(id TEXT PRIMARY KEY,bytes BLOB NOT NULL);
          CREATE VIRTUAL TABLE IF NOT EXISTS fts USING fts5(id UNINDEXED,title,body,folder,tags,tokenize='unicode61');
          PRAGMA user_version=1;
          """);
        Load();
    }
    void Load()
    {
        using var d = Cmd("SELECT payload FROM draft WHERE slot=1");
        Draft = d.ExecuteScalar() is string json ? JsonSerializer.Deserialize<Entry>(json) : null;
        using var c = Cmd("SELECT payload FROM items");
        using var r = c.ExecuteReader();
        Index.Clear();
        while (r.Read()) Index.Put(JsonSerializer.Deserialize<Entry>(r.GetString(0))!);
    }
    public void SaveDraft(Entry? e)
    {
        if (e == null || e.Empty) Exec("DELETE FROM draft");
        else Exec("INSERT OR REPLACE INTO draft VALUES(1,@p0)", JsonSerializer.Serialize(e));
        Draft = e;
    }
    void Put(Entry e, bool checkpoint = false)
    {
        var prior = Index.Get(e.Id);
        if (prior != null && (prior.Body != e.Body || prior.Title != e.Title))
        {
            using var check = Cmd("SELECT max(stamp) FROM history WHERE id=@p0", e.Id);
            if (checkpoint || check.ExecuteScalar() is not long stamp || DateTime.UtcNow.Ticks - stamp > TimeSpan.FromSeconds(30).Ticks)
                Exec("INSERT INTO history VALUES(@p0,@p1,@p2)", e.Id, DateTime.UtcNow.Ticks, JsonSerializer.Serialize(prior));
        }
        Exec("INSERT INTO items VALUES(@p0,@p1) ON CONFLICT(id) DO UPDATE SET payload=excluded.payload", e.Id, JsonSerializer.Serialize(e));
        if (prior == null || prior.Title != e.Title || prior.Body != e.Body || prior.Folder != e.Folder || prior.Tags != e.Tags)
        {
            if (prior != null) Exec("DELETE FROM fts WHERE rowid=(SELECT rowid FROM fts WHERE id=@p0)", e.Id);
            Exec("INSERT INTO fts VALUES(@p0,@p1,@p2,@p3,@p4)", e.Id, e.Title, e.Body, e.Folder, e.Tags);
        }
    }
    public void Save(Entry e, bool capture = false, bool checkpoint = false)
    {
        if (e.Empty && Index.Get(e.Id) == null) return;
        Atomic(() => { Put(e, checkpoint); if (capture) Exec("DELETE FROM draft"); });
        if (capture) Draft = null;
        Index.Put(e);
    }
    public void Batch(IEnumerable<Entry> changed)
    {
        var list = changed.Where(e => !e.Empty || Index.Get(e.Id) != null).ToArray();
        Atomic(() => { foreach (var e in list) Put(e); });
        foreach (var e in list) Index.Put(e);
    }
    public Entry Merge(Entry[] rows)
    {
        var ordered = rows.OrderBy(r => r.Created).ToArray();
        if (ordered.Length == 0 || ordered.Any(e => e.Note || e.Archive || e.Trash || Index.Get(e.Id) != e))
            throw new InvalidOperationException("Состав записей изменился. Обновите список.");
        var note = new Entry
        {
            Note = true,
            Title = ordered[0].Heading(),
            Folder = ordered.Select(i => i.Folder).Distinct().Count() == 1 ? ordered[0].Folder : "",
            Body = string.Join("\r\n\r\n",
            ordered.Select(e => $"_{e.Date:dd.MM.yyyy HH:mm}_\r\n\r\n{e.Body}")),
            Tags = string.Join(", ", ordered.SelectMany(e => e.TagList()).Distinct())
        };
        Batch(ordered.Select(e => e with { Archive = true, Converted = note.Id }).Append(note));
        return note;
    }
    public void UndoMerge(string id)
    {
        var n = Index.Get(id) ?? throw new InvalidOperationException();
        Batch(Index.All().Where(e => e.Converted == id).Select(e => e with { Archive = false, Converted = null, Trash = false })
            .Append(n with { Trash = true }));
    }
    public List<Entry> Versions(string id)
    {
        using var c = Cmd("SELECT payload FROM history WHERE id=@p0 ORDER BY stamp DESC", id);
        using var r = c.ExecuteReader(); var list = new List<Entry>();
        while (r.Read()) list.Add(JsonSerializer.Deserialize<Entry>(r.GetString(0))!);
        return list;
    }
    public void AddAsset(string id, byte[] bytes) => Exec("INSERT OR IGNORE INTO assets VALUES(@p0,@p1)", id, bytes);
    public byte[]? Asset(string id) { using var c = Cmd("SELECT bytes FROM assets WHERE id=@p0", id); return c.ExecuteScalar() as byte[]; }
    public void Backup(string path)
    {
        if (string.Equals(Path.GetFullPath(path), FilePath, StringComparison.OrdinalIgnoreCase)) throw new IOException("Выберите отдельный файл для копии.");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        using (var target = Connect(tmp)) { db.BackupDatabase(target); using var cmd = target.CreateCommand(); cmd.CommandText = "PRAGMA journal_mode=DELETE"; cmd.ExecuteNonQuery(); }
        File.Move(tmp, path, true);
    }
    public string Snapshot(string dir, string prefix = "Авто")
    {
        var path = Path.Combine(dir, $"{prefix}-{DateTime.Now:yyyyMMdd-HHmmss-ffff}.zam");
        Backup(path); return path;
    }
    public void Restore(string path)
    {
        if (string.Equals(Path.GetFullPath(path), FilePath, StringComparison.OrdinalIgnoreCase)) throw new IOException("Выберите резервную копию.");
        using var source = Connect(path, true);
        using var check = source.CreateCommand();
        check.CommandText = "PRAGMA trusted_schema=OFF; PRAGMA integrity_check";
        if ((string?)check.ExecuteScalar() != "ok") throw new InvalidDataException("Копия повреждена.");
        check.CommandText = "PRAGMA user_version";
        if (Convert.ToInt32(check.ExecuteScalar()) != 1) throw new InvalidDataException("Неверная версия копии.");
        check.CommandText = "SELECT payload FROM items UNION ALL SELECT payload FROM history UNION ALL SELECT payload FROM draft";
        using (var r = check.ExecuteReader()) while (r.Read()) if (JsonSerializer.Deserialize<Entry>(r.GetString(0))?.Body == null) throw new InvalidDataException();
        check.CommandText = "SELECT id,bytes FROM assets LIMIT 0"; check.ExecuteNonQuery();
        Snapshot(Path.Combine(Home, "Backups"), "До-восстановления");
        // Only copy rows into the application's own tables, never import executable schema.
        Exec("ATTACH DATABASE @p0 AS incoming", path);
        try
        {
            Atomic(() =>
            {
                Exec("""
                DELETE FROM items; DELETE FROM history; DELETE FROM draft; DELETE FROM assets; DELETE FROM fts;
                INSERT INTO items SELECT id,payload FROM incoming.items;
                INSERT INTO history SELECT id,stamp,payload FROM incoming.history;
                INSERT INTO draft SELECT slot,payload FROM incoming.draft;
                INSERT INTO assets SELECT id,bytes FROM incoming.assets;
                INSERT INTO fts SELECT id,json_extract(payload,'$.Title'),json_extract(payload,'$.Body'),json_extract(payload,'$.Folder'),json_extract(payload,'$.Tags') FROM items;
                """);
            });
        }
        finally { Exec("DETACH DATABASE incoming"); }
        Load();
    }
    public void Dispose() => db?.Dispose();
}

// Serialize every write, including the draft-to-entry handoff. A failed operation
// stays at the head so later snapshots can never overwrite an unsaved change.
public sealed class WriteQueue
{
    readonly Queue<(Action action, TaskCompletionSource waiter)> pending = new();
    public Exception? Error { get; private set; }
    public event Action<Exception?>? Changed;
    bool running;
    public Task Enqueue(Action action)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        pending.Enqueue((action, done)); Pump(); return done.Task;
    }
    public void Retry() { Error = null; Changed?.Invoke(null); Pump(); }
    async void Pump()
    {
        if (running || Error != null) return;
        running = true;
        while (pending.TryPeek(out var job))
        {
            try { await Task.Run(job.action); }
            catch (Exception e) { Error = e; running = false; Changed?.Invoke(e); return; }
            pending.Dequeue(); job.waiter.SetResult();
        }
        running = false;
    }
    public Task Drain() => !running && pending.Count == 0 ? Task.CompletedTask : Enqueue(() => { });
    public Task<T> Read<T>(Func<T> fn)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Enqueue(() => { try { done.SetResult(fn()); } catch (Exception e) { done.SetException(e); } });
        return done.Task;
    }
}
