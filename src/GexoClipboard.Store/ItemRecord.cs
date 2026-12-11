using System.Text.Json;
using GexoClipboard.Core;

namespace GexoClipboard.Store;

/// <summary>One row of the store, as the palette and the cleanup engine see it.</summary>
public sealed record ItemRecord
{
    public long Id { get; init; }
    public ItemKind Kind { get; init; }
    public byte[] Hash { get; init; } = Array.Empty<byte>();
    public long CreatedAtMs { get; init; }
    public long? LastUsedAtMs { get; init; }
    public int UseCount { get; init; }
    public bool Pinned { get; init; }
    public bool Truncated { get; init; }
    public long SizeBytes { get; init; }
    public string? SourceExe { get; init; }
    public string Preview { get; init; } = string.Empty;
    public string? Body { get; init; }
    public string? RawHtml { get; init; }
    public IReadOnlyList<string> Files { get; init; } = Array.Empty<string>();
    public string? ImagePath { get; init; }
    public string? ImageFormat { get; init; }
    public int? ImageWidth { get; init; }
    public int? ImageHeight { get; init; }
    public byte[]? Thumb { get; init; }

    public static string SerializeFiles(IReadOnlyList<string> files) =>
        files.Count == 0 ? "[]" : JsonSerializer.Serialize(files);

    public static IReadOnlyList<string> DeserializeFiles(string? json)
    {
        if (string.IsNullOrEmpty(json)) return Array.Empty<string>();
        try
        {
            return JsonSerializer.Deserialize<List<string>>(json) ?? (IReadOnlyList<string>)Array.Empty<string>();
        }
        catch (JsonException)
        {
            return Array.Empty<string>();
        }
    }
}

public sealed record StoreStats(
    long Items,
    long TextItems,
    long ImageItems,
    long PinnedItems,
    long DatabaseBytes,
    long ImageBytes,
    long ImageFiles)
{
    public long TotalBytes => DatabaseBytes + ImageBytes;
}
