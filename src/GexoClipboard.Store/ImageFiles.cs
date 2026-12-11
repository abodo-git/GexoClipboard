using GexoClipboard.Core;

namespace GexoClipboard.Store;

/// <summary>
/// The images folder: one file per distinct picture, named from the picture's
/// content hash with the extension of the format that was stored (section 8.3
/// and section 11 of the plan).
/// </summary>
public sealed class ImageFiles
{
    private const string TempSuffix = ".tmp";

    public ImageFiles(string imagesRoot)
    {
        ImagesRoot = imagesRoot;
        Directory.CreateDirectory(ImagesRoot);
    }

    public string ImagesRoot { get; }

    public static bool IsSupportedFormat(string? format) => format is "png" or "webp";

    public static string NormalizeFormat(string? format) =>
        format is "webp" ? "webp" : "png";

    /// <summary>The relative path a stored picture gets: "ab/abcdef....png".</summary>
    public string RelativePath(byte[] hash, string? format)
    {
        ArgumentNullException.ThrowIfNull(hash);
        if (hash.Length < 2) throw new ArgumentException("hash too short", nameof(hash));
        string hex = Convert.ToHexString(hash).ToLowerInvariant();
        string extension = NormalizeFormat(format);
        return Path.Combine(hex[..2], $"{hex}.{extension}");
    }

    public string FullPath(string relative) => Path.Combine(ImagesRoot, relative);

    /// <summary>
    /// Writes the bytes under the hash name: a temporary file in the same folder,
    /// flushed, then renamed into place, so a crash cannot leave a half-written
    /// picture that looks valid. Returns the relative path.
    /// </summary>
    public string Write(byte[] hash, string? format, byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        string relative = RelativePath(hash, format);
        string full = FullPath(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);

        string temp = full + TempSuffix;
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush(true);
        }
        File.Move(temp, full, overwrite: true);
        return relative;
    }

    public bool Delete(string? relative)
    {
        if (string.IsNullOrEmpty(relative)) return false;
        string full = FullPath(relative);
        try
        {
            if (!File.Exists(full)) return false;
            File.Delete(full);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    public IEnumerable<string> EnumerateStored()
    {
        if (!Directory.Exists(ImagesRoot)) yield break;
        foreach (var full in Directory.EnumerateFiles(ImagesRoot, "*", SearchOption.AllDirectories))
        {
            yield return Path.GetRelativePath(ImagesRoot, full);
        }
    }

    /// <summary>
    /// Deletes every file with no row pointing at it, and every temporary file left
    /// by a crash. Section 3, point 9.
    /// </summary>
    public int SweepOrphans(IEnumerable<string> referencedRelativePaths)
    {
        var referenced = new HashSet<string>(referencedRelativePaths, StringComparer.OrdinalIgnoreCase);
        int removed = 0;
        foreach (var relative in EnumerateStored().ToList())
        {
            bool isTemp = relative.EndsWith(TempSuffix, StringComparison.OrdinalIgnoreCase);
            if (!isTemp && referenced.Contains(relative)) continue;
            if (Delete(relative)) removed++;
        }
        return removed;
    }

    public long TotalBytes()
    {
        long total = 0;
        foreach (var relative in EnumerateStored())
        {
            try
            {
                total += new FileInfo(FullPath(relative)).Length;
            }
            catch (IOException)
            {
                // A file that vanished between listing and measuring is simply gone.
            }
        }
        return total;
    }

    public int Count() => EnumerateStored().Count();
}
