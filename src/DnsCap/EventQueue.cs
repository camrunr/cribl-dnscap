using Microsoft.Data.Sqlite;
using System.Text;

namespace DnsCap;

public sealed class QueueFullException : Exception { public QueueFullException() : base("Event queue quota exceeded") { } }
public sealed record QueuedEvent(long Id, string Json);
public sealed record QueueStatus(long Count, long Bytes);

public sealed class EventQueue : IAsyncDisposable
{
    private const int DeleteChunkSize = 500;
    private readonly SqliteConnection _db;
    private readonly long _maxBytes;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private long _usedBytes;
    private bool _disposed;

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
        cmd.CommandText = "PRAGMA busy_timeout=5000; PRAGMA journal_mode=WAL; PRAGMA synchronous=FULL; CREATE TABLE IF NOT EXISTS events (id INTEGER PRIMARY KEY, json TEXT NOT NULL, bytes INTEGER NOT NULL);";
        cmd.ExecuteNonQuery();
        using var sum = _db.CreateCommand();
        sum.CommandText = "SELECT COALESCE(SUM(bytes),0) FROM events";
        _usedBytes = (long)sum.ExecuteScalar()!;
    }

    public async Task EnqueueAsync(string json, CancellationToken token = default)
    {
        var bytes = Encoding.UTF8.GetByteCount(json);
        await _gate.WaitAsync(token);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_usedBytes + bytes > _maxBytes) throw new QueueFullException();
            await using var cmd = _db.CreateCommand();
            cmd.CommandText = "INSERT INTO events (json, bytes) VALUES ($json, $bytes)";
            cmd.Parameters.AddWithValue("$json", json);
            cmd.Parameters.AddWithValue("$bytes", bytes);
            await cmd.ExecuteNonQueryAsync(token);
            _usedBytes += bytes;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Inserts a batch in one transaction (one WAL sync instead of one per event).
    /// Events that would exceed the byte quota are skipped, matching
    /// <see cref="EnqueueAsync"/> semantics; returns the number accepted.
    /// </summary>
    public async Task<int> EnqueueBatchAsync(IReadOnlyList<string> jsons, CancellationToken token = default)
    {
        if (jsons.Count == 0) return 0;
        await _gate.WaitAsync(token);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var accepted = 0;
            long addedBytes = 0;
            using var tx = _db.BeginTransaction();
            await using var cmd = _db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO events (json, bytes) VALUES ($json, $bytes)";
            var json = cmd.Parameters.Add("$json", SqliteType.Text);
            var bytes = cmd.Parameters.Add("$bytes", SqliteType.Integer);
            foreach (var item in jsons)
            {
                var size = Encoding.UTF8.GetByteCount(item);
                if (_usedBytes + addedBytes + size > _maxBytes) continue;
                json.Value = item;
                bytes.Value = size;
                await cmd.ExecuteNonQueryAsync(token);
                accepted++;
                addedBytes += size;
            }
            tx.Commit();
            _usedBytes += addedBytes;
            return accepted;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<QueuedEvent>> PeekAsync(int maxCount, int maxBytes, CancellationToken token = default)
    {
        await _gate.WaitAsync(token);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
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
        finally
        {
            _gate.Release();
        }
    }

    public async Task AcknowledgeAsync(IEnumerable<long> ids, CancellationToken token = default)
    {
        var idList = ids.Distinct().ToArray();
        if (idList.Length == 0) return;

        await _gate.WaitAsync(token);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            long removedBytes = 0;
            using var tx = _db.BeginTransaction();
            for (var offset = 0; offset < idList.Length; offset += DeleteChunkSize)
            {
                var chunkLength = Math.Min(DeleteChunkSize, idList.Length - offset);
                await using var cmd = _db.CreateCommand();
                cmd.Transaction = tx;
                var placeholders = new string[chunkLength];
                for (var i = 0; i < chunkLength; i++)
                {
                    var name = $"$p{i}";
                    placeholders[i] = name;
                    cmd.Parameters.AddWithValue(name, idList[offset + i]);
                }
                cmd.CommandText = $"DELETE FROM events WHERE id IN ({string.Join(",", placeholders)}) RETURNING bytes";
                await using var reader = await cmd.ExecuteReaderAsync(token);
                while (await reader.ReadAsync(token))
                    removedBytes += reader.GetInt64(0);
            }
            tx.Commit();
            _usedBytes = Math.Max(0, _usedBytes - removedBytes);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<QueueStatus> StatusAsync(CancellationToken token = default)
    {
        await _gate.WaitAsync(token);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            await using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*), COALESCE(SUM(bytes),0) FROM events";
            await using var reader = await cmd.ExecuteReaderAsync(token);
            await reader.ReadAsync(token);
            return new QueueStatus(reader.GetInt64(0), reader.GetInt64(1));
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<long> CountAsync(CancellationToken token = default)
    {
        await _gate.WaitAsync(token);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            await using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM events";
            return (long)(await cmd.ExecuteScalarAsync(token))!;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (_disposed) return;
            _disposed = true;
            await _db.DisposeAsync();
        }
        finally
        {
            _gate.Release();
        }
        _gate.Dispose();
    }
}
