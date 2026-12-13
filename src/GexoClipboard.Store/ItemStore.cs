using System.Collections.Generic;
using System.Globalization;
using GexoClipboard.Core;
using Microsoft.Data.Sqlite;

namespace GexoClipboard.Store;

public sealed record InsertOutcome(DuplicateAction Action, long Id);

public sealed record ItemFilter(
    ItemKind? Kind = null,
    string? SourceExe = null,
    bool PinnedOnly = false,
    bool ImagesOnly = false,
    bool TextOnly = false);

/// <summary>
/// The SQLite store: one writer connection and one reader connection, both in WAL
/// mode, and the images folder beside the database (section 8).
/// </summary>
/// <summary>What the startup sweep did, and whether it refused to do anything.</summary>
public sealed record OrphanSweepResult(int Deleted, bool Skipped, int ImageFilesOnDisk, long Rows);

public sealed class ItemStore : IDisposable
{
    /// <summary>How many newest matches a search considers before ordering (section 8.4).</summary>
    public const int SearchCandidateLimit = 1000;

    private const string Columns = """
        id, kind, hash, created_at, last_used_at, use_count, pinned, truncated,
        size_bytes, source_exe, preview, body, raw_html, files, image_path,
        image_format, image_width, image_height, thumb
        """;

    private readonly StorePaths _paths;
    private readonly object _writeLock = new();
    private readonly SqliteConnection _writer;
    private readonly SqliteConnection _reader;
    private bool _disposed;

    public ItemStore(StorePaths paths)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _paths.EnsureCreated();
        Images = new ImageFiles(_paths.ImagesPath);

        _writer = new SqliteConnection(_paths.ConnectionString);
        _writer.Open();
        Schema.ApplyPragmas(_writer);

        _reader = new SqliteConnection(_paths.ConnectionString);
        _reader.Open();
        Schema.ApplyPragmas(_reader);
    }

    public StorePaths Paths => _paths;

    public ImageFiles Images { get; }

    /// <summary>Creates the schema or migrates an older one. Returns the version it started at.</summary>
    public int Initialize()
    {
        lock (_writeLock)
        {
            return Schema.Migrate(_writer, _paths);
        }
    }

    public int SchemaVersion
    {
        get
        {
            lock (_writeLock)
            {
                return Schema.CurrentVersion(_writer);
            }
        }
    }

    /// <summary>
    /// Inserts a captured item, or folds it into the row that already holds the same
    /// content. Images are written to disk first, and removed again if the insert
    /// fails, so a failed write cannot leave a picture behind.
    /// </summary>
    public InsertOutcome Insert(CapturedItem item, byte[] hash, long nowMs)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(hash);

        lock (_writeLock)
        {
            var existing = FindByHashLocked(hash);
            if (existing is not null)
            {
                // Same content again: one row, moved back to the top. The burst rule
                // (same content within three seconds) lives in the capture service,
                // which sees the copies as they arrive.
                TouchLocked(existing.Value.Id, nowMs);
                return new InsertOutcome(DuplicateAction.Touch, existing.Value.Id);
            }

            string? imageRelative = null;
            if (item.Kind == ItemKind.Image && item.ImagePng is { Length: > 0 } png)
            {
                imageRelative = Images.Write(hash, "png", png);
            }

            try
            {
                using var command = _writer.CreateCommand();
                command.CommandText = """
                    INSERT INTO items
                      (kind, hash, created_at, last_used_at, use_count, pinned, truncated,
                       size_bytes, source_exe, source_path, preview, body, raw_html, files,
                       image_path, image_format, image_width, image_height, thumb)
                    VALUES
                      ($kind, $hash, $created, NULL, 0, 0, $truncated,
                       $size, $exe, $sourcePath, $preview, $body, $rawHtml, $files,
                       $imagePath, $imageFormat, $width, $height, $thumb);
                    """;
                command.Parameters.AddWithValue("$kind", ItemKinds.Name(item.Kind));
                command.Parameters.AddWithValue("$hash", hash);
                command.Parameters.AddWithValue("$created", nowMs);
                command.Parameters.AddWithValue("$truncated", item.Truncated ? 1 : 0);
                command.Parameters.AddWithValue("$size", item.SizeBytes);
                command.Parameters.AddWithValue("$exe", (object?)NullIfEmpty(item.SourceExe) ?? DBNull.Value);
                command.Parameters.AddWithValue("$sourcePath", (object?)NullIfEmpty(item.SourcePath) ?? DBNull.Value);
                command.Parameters.AddWithValue("$preview", item.Preview);
                command.Parameters.AddWithValue("$body", (object?)NullIfEmpty(item.Body) ?? DBNull.Value);
                command.Parameters.AddWithValue("$rawHtml", (object?)NullIfEmpty(item.RawHtml) ?? DBNull.Value);
                command.Parameters.AddWithValue("$files", ItemRecord.SerializeFiles(item.Files));
                command.Parameters.AddWithValue("$imagePath", (object?)imageRelative ?? DBNull.Value);
                command.Parameters.AddWithValue("$imageFormat",
                    item.Kind == ItemKind.Image ? (object)"png" : DBNull.Value);
                command.Parameters.AddWithValue("$width",
                    item.ImageWidth > 0 ? (object)item.ImageWidth : DBNull.Value);
                command.Parameters.AddWithValue("$height",
                    item.ImageHeight > 0 ? (object)item.ImageHeight : DBNull.Value);
                command.Parameters.AddWithValue("$thumb", (object?)item.Thumb ?? DBNull.Value);
                command.ExecuteNonQuery();

                using var idCommand = _writer.CreateCommand();
                idCommand.CommandText = "SELECT last_insert_rowid();";
                long id = Convert.ToInt64(idCommand.ExecuteScalar(), CultureInfo.InvariantCulture);
                return new InsertOutcome(DuplicateAction.Insert, id);
            }
            catch
            {
                Images.Delete(imageRelative);
                throw;
            }
        }
    }

    /// <summary>Records that an entry went back to the clipboard.</summary>
    public void MarkUsed(long id, long nowMs)
    {
        lock (_writeLock)
        {
            using var command = _writer.CreateCommand();
            command.CommandText = "UPDATE items SET last_used_at = $now, use_count = use_count + 1 WHERE id = $id;";
            command.Parameters.AddWithValue("$now", nowMs);
            command.Parameters.AddWithValue("$id", id);
            command.ExecuteNonQuery();
        }
    }

    public bool SetPinned(long id, bool pinned)
    {
        lock (_writeLock)
        {
            using var command = _writer.CreateCommand();
            command.CommandText = "UPDATE items SET pinned = $pinned WHERE id = $id;";
            command.Parameters.AddWithValue("$pinned", pinned ? 1 : 0);
            command.Parameters.AddWithValue("$id", id);
            return command.ExecuteNonQuery() > 0;
        }
    }

    /// <summary>
    /// Deletes an entry completely: the row, the image file and the thumbnail, in
    /// one operation. There is no mode that hides a row and leaves its file.
    /// </summary>
    public bool Delete(long id)
    {
        lock (_writeLock)
        {
            return DeleteLocked(id);
        }
    }

    public int DeleteMany(IReadOnlyList<long> ids)
    {
        int removed = 0;
        lock (_writeLock)
        {
            // One delete at a time, each committed on its own. A batch transaction
            // would be faster but every command inside it would have to carry the
            // transaction, and one missed one throws at the worst moment.
            foreach (var id in ids)
            {
                if (DeleteLocked(id)) removed++;
            }
        }
        return removed;
    }

    public int ClearAll()
    {
        lock (_writeLock)
        {
            using var command = _writer.CreateCommand();
            command.CommandText = "DELETE FROM items;";
            int removed = command.ExecuteNonQuery();
            foreach (var relative in Images.EnumerateStored().ToList()) Images.Delete(relative);
            VacuumLocked();
            return removed;
        }
    }

    /// <summary>
    /// The startup sweep, with the one guard that keeps it from tidying away a lost database.
    /// Crash leftovers appear next to a populated store. An empty store with pictures on disk is
    /// the signature of a database that was lost or opened empty, and in that case every picture
    /// has no row pointing at it, so an unguarded sweep would delete the only surviving copy of
    /// the thing the user cares about. In that case it does nothing and says so.
    /// </summary>
    public OrphanSweepResult SweepOrphansAtStartup()
    {
        long rows = Count();
        int onDisk = Images.Count();
        if (rows == 0 && onDisk > 0)
        {
            return new OrphanSweepResult(0, true, onDisk, rows);
        }

        int deleted = SweepOrphans();
        return new OrphanSweepResult(deleted, false, onDisk, rows);
    }

    /// <summary>Deletes image files with no row, and temporary files from a crash.</summary>
    public int SweepOrphans()
    {
        lock (_writeLock)
        {
            var referenced = new List<string>();
            using (var command = _writer.CreateCommand())
            {
                command.CommandText = "SELECT image_path FROM items WHERE image_path IS NOT NULL;";
                using var reader = command.ExecuteReader();
                while (reader.Read()) referenced.Add(reader.GetString(0));
            }
            return Images.SweepOrphans(referenced);
        }
    }

    public void Vacuum()
    {
        lock (_writeLock)
        {
            VacuumLocked();
        }
    }

    /// <summary>SQLite's own integrity check, for the diagnostics report and the soak.</summary>
    public string IntegrityCheck()
    {
        using var command = _reader.CreateCommand();
        command.CommandText = "PRAGMA integrity_check;";
        return Convert.ToString(command.ExecuteScalar(), CultureInfo.InvariantCulture) ?? "unknown";
    }

    /// <summary>Files in the images folder that no row points at.</summary>
    public int CountOrphanFiles()
    {
        var referenced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var command = _reader.CreateCommand())
        {
            command.CommandText = "SELECT image_path FROM items WHERE image_path IS NOT NULL;";
            using var reader = command.ExecuteReader();
            while (reader.Read()) referenced.Add(reader.GetString(0));
        }

        int orphans = 0;
        foreach (string relative in Images.EnumerateStored())
        {
            if (!referenced.Contains(relative)) orphans++;
        }
        return orphans;
    }

    public ItemRecord? Get(long id)
    {
        using var command = _reader.CreateCommand();
        command.CommandText = $"SELECT {Columns} FROM items WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadRecord(reader) : null;
    }

    public ItemRecord? FindByHash(byte[] hash)
    {
        using var command = _reader.CreateCommand();
        command.CommandText = $"SELECT {Columns} FROM items WHERE hash = $hash;";
        command.Parameters.AddWithValue("$hash", hash);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadRecord(reader) : null;
    }

    /// <summary>
    /// What the palette shows when it opens: the newest entries, pinned first.
    /// Thumbnails come back with the rows, so the list paints without touching the
    /// images folder.
    /// </summary>
    public IReadOnlyList<ItemRecord> Recent(int limit = 50, ItemFilter? filter = null)
    {
        using var command = _reader.CreateCommand();
        command.CommandText = $"SELECT {Columns} FROM items{Where(filter)} ORDER BY pinned DESC, created_at DESC LIMIT $limit;";
        command.Parameters.AddWithValue("$limit", limit);
        AddFilterParameters(command, filter);
        return ReadAll(command);
    }

    /// <summary>
    /// Full-text search. Three characters or more per term uses the FTS5 index with a
    /// prefix match; a shorter term falls back to a LIKE scan over the newest 2,000
    /// rows, because FTS5 cannot do substrings (section 8.4).
    /// </summary>
    public IReadOnlyList<ItemRecord> Search(string? query, int limit = 50, ItemFilter? filter = null)
    {
        var terms = (query ?? string.Empty)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
        if (terms.Count == 0) return Recent(limit, filter);

        bool needsSubstring = terms.Any(t => t.Length < 3);
        using var command = _reader.CreateCommand();

        if (needsSubstring)
        {
            var clauses = new List<string>();
            for (int i = 0; i < terms.Count; i++)
            {
                clauses.Add($"(preview LIKE $like{i} ESCAPE '\\' OR body LIKE $like{i} ESCAPE '\\')");
                command.Parameters.AddWithValue($"$like{i}", "%" + EscapeLike(terms[i]) + "%");
            }
            command.CommandText = $"""
                SELECT {Columns} FROM (
                  SELECT {Columns} FROM items{Where(filter)} ORDER BY created_at DESC LIMIT 2000
                ) WHERE {string.Join(" AND ", clauses)}
                ORDER BY pinned DESC, created_at DESC LIMIT $limit;
                """;
        }
        else
        {
            var match = string.Join(" ", terms.Select(t => "\"" + t.Replace("\"", "\"\"") + "\"*"));
            // The candidate set is bounded to the newest matches, because ordering an
            // unbounded match set by (pinned, created_at) costs more than the palette
            // can spend: measured at 125 ms with 5,000 matches before this bound.
            // Pinned matches are added separately, so an old pinned entry is never
            // pushed out by the bound.
            command.CommandText = $"""
                WITH matched AS (
                  SELECT rowid AS id FROM items_fts
                  WHERE items_fts MATCH $match ORDER BY rowid DESC LIMIT {SearchCandidateLimit}
                ),
                pinned_matched AS (
                  SELECT i.id AS id FROM items i
                  JOIN items_fts ON items_fts.rowid = i.id
                  WHERE items_fts MATCH $match AND i.pinned = 1
                )
                SELECT {Columns} FROM items
                WHERE id IN (SELECT id FROM matched UNION SELECT id FROM pinned_matched){AndWhere(filter)}
                ORDER BY pinned DESC, created_at DESC LIMIT $limit;
                """;
            command.Parameters.AddWithValue("$match", match);
        }

        command.Parameters.AddWithValue("$limit", limit);
        AddFilterParameters(command, filter);
        return ReadAll(command);
    }

    public long Count()
    {
        using var command = _reader.CreateCommand();
        command.CommandText = "SELECT count(*) FROM items;";
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    public StoreStats Stats()
    {
        long total, text, images, pinned;
        using (var command = _reader.CreateCommand())
        {
            command.CommandText = """
                SELECT count(*),
                       sum(CASE WHEN kind = 'image' THEN 0 ELSE 1 END),
                       sum(CASE WHEN kind = 'image' THEN 1 ELSE 0 END),
                       sum(pinned)
                FROM items;
                """;
            using var reader = command.ExecuteReader();
            reader.Read();
            total = reader.IsDBNull(0) ? 0 : reader.GetInt64(0);
            text = reader.IsDBNull(1) ? 0 : reader.GetInt64(1);
            images = reader.IsDBNull(2) ? 0 : reader.GetInt64(2);
            pinned = reader.IsDBNull(3) ? 0 : reader.GetInt64(3);
        }
        return new StoreStats(total, text, images, pinned, _paths.DatabaseBytes,
            Images.TotalBytes(), Images.Count());
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _writer.Dispose();
        _reader.Dispose();
    }

    private bool DeleteLocked(long id)
    {
        string? imagePath = null;
        using (var lookup = _writer.CreateCommand())
        {
            lookup.CommandText = "SELECT image_path FROM items WHERE id = $id;";
            lookup.Parameters.AddWithValue("$id", id);
            var value = lookup.ExecuteScalar();
            imagePath = value is string text ? text : null;
        }

        using (var command = _writer.CreateCommand())
        {
            command.CommandText = "DELETE FROM items WHERE id = $id;";
            command.Parameters.AddWithValue("$id", id);
            if (command.ExecuteNonQuery() == 0) return false;
        }

        Images.Delete(imagePath);
        return true;
    }

    private (long Id, long CreatedAtMs)? FindByHashLocked(byte[] hash)
    {
        using var command = _writer.CreateCommand();
        command.CommandText = "SELECT id, created_at FROM items WHERE hash = $hash;";
        command.Parameters.AddWithValue("$hash", hash);
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;
        return (reader.GetInt64(0), reader.GetInt64(1));
    }

    private void TouchLocked(long id, long nowMs)
    {
        using var command = _writer.CreateCommand();
        // created_at is "the last time this content was copied", which is what the
        // list sorts on, so a repeat copy comes back to the top.
        command.CommandText = "UPDATE items SET created_at = $now WHERE id = $id;";
        command.Parameters.AddWithValue("$now", nowMs);
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Reclaims the space a delete left behind, and makes sure the deleted content is gone from
    /// both files. A full VACUUM rewrites the database; the checkpoint truncates the
    /// write-ahead log afterwards. Incremental vacuum alone leaves the old pages sitting in the
    /// database and in the -wal file, which would mean "clear history" left the cleared text
    /// readable on disk.
    /// </summary>
    private void VacuumLocked()
    {
        using (var checkpoint = _writer.CreateCommand())
        {
            checkpoint.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
            checkpoint.ExecuteNonQuery();
        }
        using (var vacuum = _writer.CreateCommand())
        {
            vacuum.CommandText = "VACUUM;";
            vacuum.ExecuteNonQuery();
        }
        using (var truncate = _writer.CreateCommand())
        {
            truncate.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
            truncate.ExecuteNonQuery();
        }
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;

    private static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private static string Where(ItemFilter? filter)
    {
        var clauses = new List<string>();
        if (filter?.Kind is { } kind) clauses.Add("kind = @kind");
        if (!string.IsNullOrEmpty(filter?.SourceExe)) clauses.Add("source_exe = @exe");
        if (filter?.PinnedOnly == true) clauses.Add("pinned = 1");
        if (filter?.ImagesOnly == true) clauses.Add("kind = 'image'");
        if (filter?.TextOnly == true) clauses.Add("kind <> 'image'");
        return clauses.Count == 0 ? string.Empty : " WHERE " + string.Join(" AND ", clauses);
    }

    private static string AndWhere(ItemFilter? filter)
    {
        string where = Where(filter);
        return where.Length == 0 ? string.Empty : " AND " + where[" WHERE ".Length..];
    }

    private static void AddFilterParameters(SqliteCommand command, ItemFilter? filter)
    {
        if (filter?.Kind is { } kind) command.Parameters.AddWithValue("@kind", ItemKinds.Name(kind));
        if (!string.IsNullOrEmpty(filter?.SourceExe)) command.Parameters.AddWithValue("@exe", filter.SourceExe);
    }

    private static IReadOnlyList<ItemRecord> ReadAll(SqliteCommand command)
    {
        var rows = new List<ItemRecord>();
        using var reader = command.ExecuteReader();
        while (reader.Read()) rows.Add(ReadRecord(reader));
        return rows;
    }

    private static ItemRecord ReadRecord(SqliteDataReader reader)
    {
        ItemKinds.TryParse(reader.GetString(1), out var kind);
        return new ItemRecord
        {
            Id = reader.GetInt64(0),
            Kind = kind,
            Hash = (byte[])reader.GetValue(2),
            CreatedAtMs = reader.GetInt64(3),
            LastUsedAtMs = reader.IsDBNull(4) ? null : reader.GetInt64(4),
            UseCount = reader.GetInt32(5),
            Pinned = reader.GetInt32(6) != 0,
            Truncated = reader.GetInt32(7) != 0,
            SizeBytes = reader.GetInt64(8),
            SourceExe = reader.IsDBNull(9) ? null : reader.GetString(9),
            Preview = reader.GetString(10),
            Body = reader.IsDBNull(11) ? null : reader.GetString(11),
            RawHtml = reader.IsDBNull(12) ? null : reader.GetString(12),
            Files = ItemRecord.DeserializeFiles(reader.IsDBNull(13) ? null : reader.GetString(13)),
            ImagePath = reader.IsDBNull(14) ? null : reader.GetString(14),
            ImageFormat = reader.IsDBNull(15) ? null : reader.GetString(15),
            ImageWidth = reader.IsDBNull(16) ? null : reader.GetInt32(16),
            ImageHeight = reader.IsDBNull(17) ? null : reader.GetInt32(17),
            Thumb = reader.IsDBNull(18) ? null : (byte[])reader.GetValue(18),
        };
    }
}
