using System.Text;
using GexoClipboard.Core;

namespace GexoClipboard.Store;

public enum CleanupMode
{
    /// <summary>Delete entries older than a moment he picks.</summary>
    ByAge = 0,

    /// <summary>Shrink the store to a size he names, oldest first.</summary>
    ByTotalSize,

    /// <summary>Images only, or text only.</summary>
    ByContentType,
}

public sealed record CleanupRequest(
    CleanupMode Mode,
    long? OlderThanMs = null,
    long? TargetBytes = null,
    ItemKind? Kind = null);

/// <summary>
/// What a cleanup would do, before it does anything. Section 12.2: the count, the
/// bytes, and the oldest and newest entry that would go.
/// </summary>
public sealed record CleanupPreview(
    CleanupRequest Request,
    IReadOnlyList<long> Ids,
    long Count,
    long Bytes,
    long ImageBytes,
    ItemRecord? Oldest,
    ItemRecord? Newest)
{
    public long DatabaseBytes => Bytes - ImageBytes;

    public bool Empty => Count == 0;
}

public sealed record CleanupResult(int Deleted, long Bytes, bool Vacuumed);

/// <summary>
/// Cleanup: age, total size, or content type, with pinned entries never touched.
/// Nothing runs unless it is asked to, and <see cref="Apply"/> only accepts a preview
/// he has seen, so a count cannot change between the promise and the deletion.
/// </summary>
public sealed class CleanupEngine
{
    private readonly ItemStore _store;

    public CleanupEngine(ItemStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
    }

    /// <summary>
    /// Builds the plan. Only unpinned entries are ever candidates, whatever the mode
    /// says, and the order is oldest first so the boundary is the newest entry that
    /// will go.
    /// </summary>
    public CleanupPreview Preview(CleanupRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var candidates = _store.Recent(int.MaxValue, new ItemFilter())
            .Where(item => !item.Pinned)
            .OrderBy(item => item.CreatedAtMs)
            .ToList();

        IEnumerable<ItemRecord> selected;
        switch (request.Mode)
        {
            case CleanupMode.ByAge:
                if (request.OlderThanMs is not { } cutoff)
                    throw new ArgumentException("ByAge needs OlderThanMs", nameof(request));
                selected = candidates.Where(item => item.CreatedAtMs < cutoff);
                break;

            case CleanupMode.ByContentType:
                if (request.Kind is not { } kind)
                    throw new ArgumentException("ByContentType needs Kind", nameof(request));
                selected = kind == ItemKind.Image
                    ? candidates.Where(item => item.Kind == ItemKind.Image)
                    : candidates.Where(item => item.Kind != ItemKind.Image);
                break;

            case CleanupMode.ByTotalSize:
                if (request.TargetBytes is not { } target)
                    throw new ArgumentException("ByTotalSize needs TargetBytes", nameof(request));
                long total = candidates.Sum(item => BytesOf(item));
                var chosen = new List<ItemRecord>();
                foreach (var item in candidates)
                {
                    if (total <= target) break;
                    chosen.Add(item);
                    total -= BytesOf(item);
                }
                selected = chosen;
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(request), request.Mode, "unknown mode");
        }

        var list = selected.ToList();
        long bytes = 0;
        long imageBytes = 0;
        foreach (var item in list)
        {
            long row = BytesOf(item);
            bytes += row;
            imageBytes += ImageBytesOf(item);
        }

        return new CleanupPreview(
            request,
            list.Select(item => item.Id).ToList(),
            list.Count,
            bytes,
            imageBytes,
            list.FirstOrDefault(),
            list.LastOrDefault());
    }

    /// <summary>
    /// Deletes exactly what the preview promised: the rows, their image files and their
    /// thumbnails, then a vacuum. Returns what actually went.
    /// </summary>
    public CleanupResult Apply(CleanupPreview preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        if (preview.Count == 0) return new CleanupResult(0, 0, false);

        int deleted = _store.DeleteMany(preview.Ids);
        _store.Vacuum();
        return new CleanupResult(deleted, preview.Bytes, true);
    }

    /// <summary>
    /// What one entry costs: its image file when it has one, plus the bytes the row
    /// itself carries. The file part is exact; the row part is the stored text and
    /// thumbnail, which is what a vacuum would actually hand back.
    /// </summary>
    public long BytesOf(ItemRecord item) => RowBytesOf(item) + ImageBytesOf(item);

    private long ImageBytesOf(ItemRecord item)
    {
        if (string.IsNullOrEmpty(item.ImagePath)) return 0;
        try
        {
            var file = new FileInfo(_store.Images.FullPath(item.ImagePath));
            return file.Exists ? file.Length : 0;
        }
        catch (IOException)
        {
            return 0;
        }
    }

    private static long RowBytesOf(ItemRecord item)
    {
        long bytes = item.Thumb?.Length ?? 0;
        bytes += Encoding.UTF8.GetByteCount(item.Preview ?? string.Empty);
        bytes += Encoding.UTF8.GetByteCount(item.Body ?? string.Empty);
        bytes += Encoding.UTF8.GetByteCount(item.RawHtml ?? string.Empty);
        bytes += Encoding.UTF8.GetByteCount(item.SourceExe ?? string.Empty);
        foreach (var file in item.Files) bytes += Encoding.UTF8.GetByteCount(file);
        return bytes;
    }
}
