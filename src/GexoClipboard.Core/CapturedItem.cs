using System.Security.Cryptography;
using System.Text;

namespace GexoClipboard.Core;

public enum ItemKind
{
    Text = 0,
    Files,
    Html,
    Url,
    Image,
}

public static class CaptureLimits
{
    /// <summary>Text body cap. Section 7.5 of the plan.</summary>
    public const int MaxTextBytes = 1 << 20;

    /// <summary>HTML cap: the fragment and its plain text are kept, the document is not.</summary>
    public const int MaxHtmlBytes = 2 << 20;

    public const int MaxPaths = 1000;

    public const int PreviewChars = 500;

    /// <summary>Same content again inside this window is a burst, not a new entry.</summary>
    public const int BurstWindowMs = 3000;

    /// <summary>Images over this many pixels are refused rather than decoded.</summary>
    public const long MaxImagePixels = 32_000_000;

    /// <summary>Encoded image cap.</summary>
    public const int MaxImageBytes = 40 << 20;
}

/// <summary>One copy, on its way from the clipboard to the store.</summary>
public sealed class CapturedItem
{
    public ItemKind Kind { get; set; } = ItemKind.Text;

    /// <summary>Text, the HTML fragment's text, a URL, or empty for files and images.</summary>
    public string Body { get; set; } = string.Empty;

    /// <summary>The rebuilt "HTML Format" payload, when <see cref="Kind"/> is HTML.</summary>
    public string RawHtml { get; set; } = string.Empty;

    public string Preview { get; set; } = string.Empty;

    public List<string> Files { get; } = new();

    /// <summary>PNG bytes while capturing an image. The store writes these to disk and drops them.</summary>
    public byte[]? ImagePng { get; set; }

    public int ImageWidth { get; set; }

    public int ImageHeight { get; set; }

    /// <summary>256 px thumbnail for the palette. Never the full picture.</summary>
    public byte[]? Thumb { get; set; }

    public string SourceExe { get; set; } = string.Empty;

    public string SourcePath { get; set; } = string.Empty;

    /// <summary>Size of the original copy, before any cap.</summary>
    public long SizeBytes { get; set; }

    public bool Truncated { get; set; }
}

public static class ItemKinds
{
    public static string Name(ItemKind kind) => kind switch
    {
        ItemKind.Text => "text",
        ItemKind.Files => "files",
        ItemKind.Html => "html",
        ItemKind.Url => "url",
        ItemKind.Image => "image",
        _ => "text",
    };

    public static bool TryParse(string? name, out ItemKind kind)
    {
        switch (name)
        {
            case "text": kind = ItemKind.Text; return true;
            case "files": kind = ItemKind.Files; return true;
            case "html": kind = ItemKind.Html; return true;
            case "url": kind = ItemKind.Url; return true;
            case "image": kind = ItemKind.Image; return true;
            default: kind = ItemKind.Text; return false;
        }
    }
}

public static class ItemCaps
{
    /// <summary>
    /// Applies the size caps in place. Returns true when something was cut.
    /// </summary>
    public static bool Apply(CapturedItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        bool cut = false;
        long size = Encoding.UTF8.GetByteCount(item.Body);
        foreach (var file in item.Files) size += Encoding.UTF8.GetByteCount(file);
        if (item.ImagePng is { } png) size += png.Length;
        item.SizeBytes = size;

        if (item.Kind == ItemKind.Html)
        {
            if (Encoding.UTF8.GetByteCount(item.Body) > CaptureLimits.MaxHtmlBytes)
            {
                item.Body = Truncate(item.Body, CaptureLimits.MaxHtmlBytes);
                item.RawHtml = string.Empty;
                cut = true;
            }
        }
        else if (item.Kind is ItemKind.Text or ItemKind.Url)
        {
            if (Encoding.UTF8.GetByteCount(item.Body) > CaptureLimits.MaxTextBytes)
            {
                item.Body = Truncate(item.Body, CaptureLimits.MaxTextBytes);
                cut = true;
            }
        }

        if (item.Files.Count > CaptureLimits.MaxPaths)
        {
            item.Files.RemoveRange(CaptureLimits.MaxPaths, item.Files.Count - CaptureLimits.MaxPaths);
            cut = true;
        }

        if (cut) item.Truncated = true;
        return cut;
    }

    /// <summary>Cuts a string so its UTF-8 form fits in the limit, never splitting a character.</summary>
    public static string Truncate(string text, int maxBytes)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        if (Encoding.UTF8.GetByteCount(text) <= maxBytes) return text;

        int bytes = 0;
        int index = 0;
        while (index < text.Length)
        {
            int width = char.IsHighSurrogate(text[index]) && index + 1 < text.Length ? 2 : 1;
            int add = Encoding.UTF8.GetByteCount(text.AsSpan(index, width));
            if (bytes + add > maxBytes) break;
            bytes += add;
            index += width;
        }
        return text[..index];
    }
}

public static class Preview
{
    /// <summary>
    /// A single-line preview: whitespace collapsed, cut at
    /// <see cref="CaptureLimits.PreviewChars"/> characters.
    /// </summary>
    public static string Build(ItemKind kind, string? body, IReadOnlyList<string>? files = null)
    {
        string source;
        if (kind == ItemKind.Files)
        {
            if (files is null || files.Count == 0) return string.Empty;
            source = files[0];
            if (files.Count > 1) source += $" (+{files.Count - 1} more)";
        }
        else
        {
            source = body ?? string.Empty;
        }

        var collapsed = new StringBuilder(Math.Min(source.Length, CaptureLimits.PreviewChars * 2));
        bool lastWasSpace = false;
        foreach (var c in source)
        {
            if (char.IsWhiteSpace(c))
            {
                if (collapsed.Length > 0 && !lastWasSpace) collapsed.Append(' ');
                lastWasSpace = true;
            }
            else
            {
                collapsed.Append(c);
                lastWasSpace = false;
            }
            if (collapsed.Length >= CaptureLimits.PreviewChars * 4) break;
        }

        var text = collapsed.ToString().TrimEnd();
        if (text.Length <= CaptureLimits.PreviewChars) return text;

        int cut = CaptureLimits.PreviewChars;
        if (char.IsHighSurrogate(text[cut - 1])) cut--;
        return text[..cut];
    }
}

public static class ItemHasher
{
    /// <summary>
    /// Content identity: the kind plus the payload that would be pasted back.
    /// Two copies with the same identity are one row, and one image file.
    /// </summary>
    public static byte[] Hash(CapturedItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var payload = new StringBuilder(item.Body.Length + 32);
        payload.Append(ItemKinds.Name(item.Kind));
        payload.Append('\0');
        if (item.Kind == ItemKind.Files)
        {
            for (int i = 0; i < item.Files.Count; i++)
            {
                if (i > 0) payload.Append('\n');
                payload.Append(item.Files[i]);
            }
        }
        else if (item.Kind == ItemKind.Image && item.ImagePng is { Length: > 0 } png)
        {
            return SHA256.HashData(png);
        }
        else
        {
            payload.Append(item.Body);
        }
        return SHA256.HashData(Encoding.UTF8.GetBytes(payload.ToString()));
    }

    public static string ToHex(byte[] hash) => Convert.ToHexString(hash).ToLowerInvariant();
}

public enum DuplicateAction
{
    Insert = 0,
    Touch,
    IgnoreBurst,
}

public static class DuplicatePolicy
{
    public static DuplicateAction Decide(bool exists, long nowMs, long existingLastCaptureMs,
        int burstWindowMs = CaptureLimits.BurstWindowMs)
    {
        if (!exists) return DuplicateAction.Insert;
        if (nowMs - existingLastCaptureMs < burstWindowMs) return DuplicateAction.IgnoreBurst;
        return DuplicateAction.Touch;
    }
}
