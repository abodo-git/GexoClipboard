using Microsoft.Data.Sqlite;

namespace GexoClipboard.Store;

/// <summary>
/// The schema and its migrations. Forward only, numbered by
/// <c>PRAGMA user_version</c>, each step in a transaction (section 8.6).
/// </summary>
public static class Schema
{
    public const int Version = 1;

    /// <summary>The three triggers that keep the FTS index in step with the rows.</summary>
    public const string Triggers = """
        CREATE TRIGGER items_ai AFTER INSERT ON items BEGIN
          INSERT INTO items_fts(rowid, preview, body) VALUES (new.id, new.preview, new.body);
        END;
        CREATE TRIGGER items_ad AFTER DELETE ON items BEGIN
          INSERT INTO items_fts(items_fts, rowid, preview, body)
          VALUES ('delete', old.id, old.preview, old.body);
        END;
        CREATE TRIGGER items_au AFTER UPDATE ON items BEGIN
          INSERT INTO items_fts(items_fts, rowid, preview, body)
          VALUES ('delete', old.id, old.preview, old.body);
          INSERT INTO items_fts(rowid, preview, body) VALUES (new.id, new.preview, new.body);
        END;
        """;

    public const string CreateV1 = Tables + Triggers;

    private const string Tables = """
        CREATE TABLE items (
          id            INTEGER PRIMARY KEY,
          kind          TEXT    NOT NULL CHECK (kind IN ('text','files','html','url','image')),
          hash          BLOB    NOT NULL UNIQUE,
          created_at    INTEGER NOT NULL,
          last_used_at  INTEGER,
          use_count     INTEGER NOT NULL DEFAULT 0,
          pinned        INTEGER NOT NULL DEFAULT 0,
          truncated     INTEGER NOT NULL DEFAULT 0,
          size_bytes    INTEGER NOT NULL,
          source_exe    TEXT,
          source_path   TEXT,
          preview       TEXT    NOT NULL,
          body          TEXT,
          raw_html      TEXT,
          files         TEXT,
          image_path    TEXT,
          image_format  TEXT,
          image_width   INTEGER,
          image_height  INTEGER,
          thumb         BLOB
        );

        CREATE INDEX items_recent ON items(pinned DESC, created_at DESC);
        CREATE INDEX items_source ON items(source_exe, created_at DESC);
        CREATE INDEX items_created ON items(created_at);

        CREATE VIRTUAL TABLE items_fts USING fts5(
          preview, body,
          content = 'items', content_rowid = 'id',
          tokenize = "unicode61 remove_diacritics 2"
        );

        CREATE TABLE meta (key TEXT PRIMARY KEY, value TEXT);
        """;

    /// <summary>Applies the pragmas the store runs with. Called on every connection.</summary>
    public static void ApplyPragmas(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode = WAL;
            PRAGMA synchronous = NORMAL;
            PRAGMA foreign_keys = ON;
            """;
        command.ExecuteNonQuery();
    }

    public static int CurrentVersion(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        return Convert.ToInt32(command.ExecuteScalar() ?? 0);
    }

    /// <summary>
    /// Brings an empty or older database up to <see cref="Version"/>. Returns the
    /// version it started at.
    /// </summary>
    public static int Migrate(SqliteConnection connection, StorePaths paths)
    {
        int from = CurrentVersion(connection);
        if (from >= Version) return from;

        if (from == 0)
        {
            using var transaction = connection.BeginTransaction();
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = CreateV1;
                command.ExecuteNonQuery();
            }
            using (var version = connection.CreateCommand())
            {
                version.Transaction = transaction;
                version.CommandText = $"PRAGMA user_version = {Version};";
                version.ExecuteNonQuery();
            }
            transaction.Commit();
        }

        return from;
    }
}
