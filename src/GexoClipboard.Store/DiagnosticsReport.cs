using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace GexoClipboard.Store;

/// <summary>
/// Counters only. No clipboard content, no previews, no file names, no folder paths: this file
/// is meant to be safe to hand to someone who is helping, which is why it never touches the
/// body, preview, files or image columns.
/// </summary>
public static class DiagnosticsReport
{
    public static string Build(ItemStore store, IReadOnlyDictionary<string, string>? extra = null)
    {
        ArgumentNullException.ThrowIfNull(store);

        StoreStats stats = store.Stats();
        var text = new StringBuilder();
        text.AppendLine("gexoclipboard diagnostics");
        text.AppendLine("generated_utc=" + DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        text.AppendLine("schema_version=" + store.SchemaVersion.ToString(CultureInfo.InvariantCulture));
        text.AppendLine("items=" + stats.Items.ToString(CultureInfo.InvariantCulture));
        text.AppendLine("text_items=" + stats.TextItems.ToString(CultureInfo.InvariantCulture));
        text.AppendLine("image_items=" + stats.ImageItems.ToString(CultureInfo.InvariantCulture));
        text.AppendLine("pinned_items=" + stats.PinnedItems.ToString(CultureInfo.InvariantCulture));
        text.AppendLine("database_bytes=" + stats.DatabaseBytes.ToString(CultureInfo.InvariantCulture));
        text.AppendLine("image_bytes=" + stats.ImageBytes.ToString(CultureInfo.InvariantCulture));
        text.AppendLine("image_files=" + stats.ImageFiles.ToString(CultureInfo.InvariantCulture));
        text.AppendLine("integrity=" + store.IntegrityCheck());
        text.AppendLine("orphan_files=" + store.CountOrphanFiles().ToString(CultureInfo.InvariantCulture));
        // The startup sweep refuses to delete when the database is empty and pictures are on
        // disk, because that is what a lost database looks like. Say which state this store is in.
        text.AppendLine("orphan_sweep=" + (stats.Items == 0 && stats.ImageFiles > 0
            ? "skipped_empty_database_with_images"
            : "normal"));

        if (extra is not null)
        {
            foreach (var pair in extra)
            {
                if (string.IsNullOrEmpty(pair.Key)) continue;
                text.AppendLine(pair.Key + "=" + pair.Value);
            }
        }

        return text.ToString();
    }

    public static string Write(ItemStore store, string path, IReadOnlyDictionary<string, string>? extra = null)
    {
        string text = Build(store, extra);
        File.WriteAllText(path, text);
        return text;
    }
}
