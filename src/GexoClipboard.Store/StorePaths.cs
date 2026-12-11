using Microsoft.Data.Sqlite;

namespace GexoClipboard.Store;

/// <summary>
/// Where the store lives: the database file and the images folder, both under
/// one root. Section 8.1 of the plan.
/// </summary>
public sealed class StorePaths
{
    public StorePaths(string root)
    {
        if (string.IsNullOrWhiteSpace(root)) throw new ArgumentException("root is required", nameof(root));
        Root = root;
        DatabasePath = Path.Combine(root, "history.db");
        ImagesPath = Path.Combine(root, "images");
    }

    public string Root { get; }

    public string DatabasePath { get; }

    public string ImagesPath { get; }

    public static StorePaths Default => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GexoClipboard"));

    public void EnsureCreated()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(ImagesPath);
    }

    public string ConnectionString => new SqliteConnectionStringBuilder
    {
        DataSource = DatabasePath,
        Mode = SqliteOpenMode.ReadWriteCreate,
        Cache = SqliteCacheMode.Shared,
        Pooling = false,
    }.ToString();

    public long DatabaseBytes => File.Exists(DatabasePath) ? new FileInfo(DatabasePath).Length : 0;
}
