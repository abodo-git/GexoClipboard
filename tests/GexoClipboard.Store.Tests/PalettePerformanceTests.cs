using System.Diagnostics;
using System.Text;
using GexoClipboard.Core;
using GexoClipboard.Store;
using Microsoft.Data.Sqlite;
using Xunit;
using Xunit.Abstractions;

namespace GexoClipboard.Store.Tests;

/// <summary>
/// The palette's data path at a realistic worst case: 100,000 text entries and
/// 5,000 images. Two numbers are reported, not asserted in prose: the time to load
/// what the palette needs for its first paint, and the time to answer a search that
/// matches thousands of rows. The ceilings below are loose on purpose, so a
/// catastrophe fails the build while the real numbers go to docs/perf.md.
/// </summary>
public class PalettePerformanceTests
{
    private const int TextEntries = 100_000;
    private const int ImageEntries = 5_000;

    private readonly ITestOutputHelper _output;

    public PalettePerformanceTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void PaletteOpenAndSearchAtOneHundredThousandEntries()
    {
        using var temp = new TempStore();
        var buildTime = BuildCorpus(temp);
        var store = temp.Store;
        var stats = store.Stats();

        _output.WriteLine($"corpus: {stats.TextItems} text, {stats.ImageItems} images, " +
                          $"db {stats.DatabaseBytes / 1024} KB, images {stats.ImageBytes / 1024} KB, " +
                          $"build {buildTime.TotalSeconds:F1}s");

        // Warm the page cache the way opening the app twice would.
        store.Recent(50);

        var openTimes = new List<double>();
        for (int i = 0; i < 5; i++)
        {
            var sw = Stopwatch.StartNew();
            var page = store.Recent(50);
            sw.Stop();
            Assert.Equal(50, page.Count);
            openTimes.Add(sw.Elapsed.TotalMilliseconds);
        }

        // A term that matches thousands of rows.
        var matchCount = store.Search("meeting", 1_000).Count;
        Assert.True(matchCount >= 1_000, $"expected thousands of matches, got {matchCount}");

        var searchTimes = new List<double>();
        var terms = new[] { "meeting", "report", "line", "notes", "budget", "مرحبا", "project", "client" };
        for (int round = 0; round < 3; round++)
        {
            foreach (var term in terms)
            {
                var sw = Stopwatch.StartNew();
                var rows = store.Search(term, 50);
                sw.Stop();
                Assert.NotEmpty(rows);
                searchTimes.Add(sw.Elapsed.TotalMilliseconds);
            }
        }

        var twoChar = Measure(() => store.Search("et", 50));

        searchTimes.Sort();
        double p95 = searchTimes[(int)Math.Floor(searchTimes.Count * 0.95) - 1];
        double openMedian = Median(openTimes);

        _output.WriteLine(FormattableString.Invariant(
            $"palette_open_first_page_ms: median {openMedian:F1}, worst {openTimes.Max():F1}"));
        _output.WriteLine(FormattableString.Invariant(
            $"search_p95_ms: {p95:F1}, median {Median(searchTimes):F1}, worst {searchTimes.Max():F1}"));
        _output.WriteLine(FormattableString.Invariant($"search_two_char_fallback_ms: {twoChar:F1}"));
        _output.WriteLine($"rows_matching_meeting: {matchCount}");

        Assert.True(openMedian < 2_000, $"palette first page took {openMedian:F0} ms");
        Assert.True(p95 < 2_000, $"search p95 took {p95:F0} ms");
    }

    private static double Measure(Action action)
    {
        var sw = Stopwatch.StartNew();
        action();
        sw.Stop();
        return sw.Elapsed.TotalMilliseconds;
    }

    private static double Median(List<double> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        return sorted[sorted.Count / 2];
    }

    private TimeSpan BuildCorpus(TempStore temp)
    {
        var started = Stopwatch.StartNew();
        var random = new Random(1234);
        var words = new[]
        {
            "meeting", "report", "line", "notes", "budget", "project", "client",
            "invoice", "schedule", "design", "review", "release", "مرحبا", "بالعالم",
        };

        using var connection = new SqliteConnection(temp.Paths.ConnectionString);
        connection.Open();
        Execute(connection, "PRAGMA journal_mode = WAL;");
        // Index once at the end instead of per row: this is a benchmark fixture, not
        // the capture path, and 105,000 trigger firings would only measure SQLite.
        Execute(connection, "DROP TRIGGER items_ai; DROP TRIGGER items_ad; DROP TRIGGER items_au;");

        using (var transaction = connection.BeginTransaction())
        {
            InsertTextRows(connection, transaction, words, random);
            transaction.Commit();
        }

        Execute(connection, "INSERT INTO items_fts(items_fts) VALUES('rebuild');");
        Execute(connection, Schema.Triggers);

        WriteImageRows(temp, random);
        return started.Elapsed;
    }

    private static void InsertTextRows(SqliteConnection connection, SqliteTransaction transaction,
        string[] words, Random random)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO items (kind, hash, created_at, use_count, pinned, truncated, size_bytes,
                               source_exe, preview, body)
            VALUES ('text', $hash, $created, 0, 0, 0, $size, $exe, $preview, $body);
            """;
        var hash = command.Parameters.Add("$hash", SqliteType.Blob);
        var created = command.Parameters.Add("$created", SqliteType.Integer);
        var size = command.Parameters.Add("$size", SqliteType.Integer);
        var exe = command.Parameters.Add("$exe", SqliteType.Text);
        var preview = command.Parameters.Add("$preview", SqliteType.Text);
        var body = command.Parameters.Add("$body", SqliteType.Text);

        var sources = new[] { "notepad.exe", "chrome.exe", "code.exe", "slack.exe", "excel.exe" };
        for (int i = 0; i < TextEntries; i++)
        {
            string word = words[i % words.Length];
            string text = $"{word} {i} " + string.Join(' ', Enumerable.Range(0, 12).Select(_ => words[random.Next(words.Length)]))
                          + " the quick brown fox jumps over the lazy dog while the palette stays fast";
            hash.Value = HashFor(i);
            created.Value = 1_700_000_000_000L + i * 1_000L;
            size.Value = Encoding.UTF8.GetByteCount(text);
            exe.Value = sources[i % sources.Length];
            preview.Value = text[..Math.Min(120, text.Length)];
            body.Value = text;
            command.ExecuteNonQuery();
        }
    }

    private static void WriteImageRows(TempStore temp, Random random)
    {
        var png = new byte[8 * 1024];
        var thumb = new byte[2 * 1024];
        using var connection = new SqliteConnection(temp.Paths.ConnectionString);
        connection.Open();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO items (kind, hash, created_at, use_count, pinned, truncated, size_bytes,
                               source_exe, preview, image_path, image_format, image_width,
                               image_height, thumb)
            VALUES ('image', $hash, $created, 0, 0, 0, $size, 'mspaint.exe', '', $path, 'png',
                    1920, 1080, $thumb);
            """;
        var hashParam = command.Parameters.Add("$hash", SqliteType.Blob);
        var created = command.Parameters.Add("$created", SqliteType.Integer);
        var size = command.Parameters.Add("$size", SqliteType.Integer);
        var path = command.Parameters.Add("$path", SqliteType.Text);
        var thumbParam = command.Parameters.Add("$thumb", SqliteType.Blob);

        for (int i = 0; i < ImageEntries; i++)
        {
            random.NextBytes(png);
            random.NextBytes(thumb);
            var hash = HashFor(TextEntries + i);
            string relative = temp.Store.Images.Write(hash, "png", png);
            hashParam.Value = hash;
            created.Value = 1_700_000_000_000L + (TextEntries + i) * 1_000L;
            size.Value = png.Length;
            path.Value = relative;
            thumbParam.Value = thumb;
            command.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    private static byte[] HashFor(int index)
    {
        var hash = new byte[32];
        hash[0] = 0x47;
        BitConverter.GetBytes(index).CopyTo(hash, 1);
        BitConverter.GetBytes(~index).CopyTo(hash, 5);
        return hash;
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
