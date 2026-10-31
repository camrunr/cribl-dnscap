using Microsoft.Data.Sqlite;
using System.Text;

namespace DnsCap;

public sealed class QueueFullException : Exception { public QueueFullException() : base("Event queue quota exceeded") { } }
public sealed record QueuedEvent(long Id, string Json);
public sealed record QueueStatus(long Count, long Bytes);

public sealed class EventQueue : IAsyncDisposable
{
    private readonly SqliteConnection _db;
    private readonly long _maxBytes;

    public EventQueue(string path, long maxBytes)
    {
        if (maxBytes <= 0) throw new ArgumentOutOfRangeException(nameof(maxBytes));
        _maxBytes = maxBytes;
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        Directory.CreateDirectory(dir!);
        SQLitePCL.Batteries.Init();
        _db = new SqliteConnection($"Data Source={path};Pooling=False");
        _db.Open();
        using var cmd = _db.CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=FULL; CREATE TABLE IF NOT EXISTS events (id INTEGER PRIMARY KEY, json TEXT NOT NULL, bytes INTEGER NOT NULL);";
        cmd.ExecuteNonQuery();
    }

    public async Task EnqueueAsync(string json, CancellationToken token = default)
    {
        var bytes = Encoding.UTF8.GetByteCount(json);
        using var tx = _db.BeginTransaction();
        await using var count = _db.CreateCommand();
        count.Transaction = tx;
        count.CommandText = "SELECT COALESCE(SUM(bytes),0) FROM events";
        var used = (long)(await count.ExecuteScalarAsync(token))!;
        if (used + bytes > _maxBytes) throw new QueueFullException();
        await using var cmd = _db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO events (json, bytes) VALUES ($json, $bytes)";
        cmd.Parameters.AddWithValue("$json", json);
        cmd.Parameters.AddWithValue("$bytes", bytes);
        await cmd.ExecuteNonQueryAsync(token);
        tx.Commit();
    }

    public async Task<IReadOnlyList<QueuedEvent>> PeekAsync(int maxCount, int maxBytes, CancellationToken token = default)
    {
        var result = new List<QueuedEvent>();
        await using var cmd = _db.CreateCommand();
        cmd.CommandText = "SELECT id, json, bytes FROM events ORDER BY id LIMIT $max";
        cmd.Parameters.AddWithValue("$max", maxCount);
        await using var reader = await cmd.ExecuteReaderAsync(token);
        var used = 0;
        while (await reader.ReadAsync(token))
        {
            var bytes = reader.GetInt32(2);
            if (result.Count > 0 && used + bytes > maxBytes) break;
            result.Add(new QueuedEvent(reader.GetInt64(0), reader.GetString(1)));
            used += bytes;
        }
        return result;
    }

    public async Task AcknowledgeAsync(IEnumerable<long> ids, CancellationToken token = default)
    {
        using var tx = _db.BeginTransaction();
        foreach (var id in ids)
        {
            await using var cmd = _db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM events WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", id);
            await cmd.ExecuteNonQueryAsync(token);
        }
        tx.Commit();
    }

    public async Task<QueueStatus> StatusAsync(CancellationToken token = default)
    {
        await using var cmd = _db.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*), COALESCE(SUM(bytes),0) FROM events";
        await using var reader = await cmd.ExecuteReaderAsync(token);
        await reader.ReadAsync(token);
        return new QueueStatus(reader.GetInt64(0), reader.GetInt64(1));
    }

    public async Task<long> CountAsync(CancellationToken token = default)
    {
        await using var cmd = _db.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM events";
        return (long)(await cmd.ExecuteScalarAsync(token))!;
    }

    public async ValueTask DisposeAsync() => await _db.DisposeAsync();
}
