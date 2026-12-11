using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using GexoClipboard.Core;
using GexoClipboard.Store;

namespace GexoClipboard.Platform;

public sealed record ClipboardReadResult(
    bool Opened,
    CaptureOutcome? Outcome,
    ClipboardFacts Facts,
    string? Error);

/// <summary>
/// Reads the clipboard once. The flags are read first and handed to
/// <see cref="CaptureService"/>, which decides; the payload is read only when the
/// decision is to capture, and only inside the same open clipboard scope.
/// </summary>
public sealed class ClipboardReader
{
    private const int MaxRawReadBytes = 16 << 20;
    private const int MaxTextReadBytes = 8 << 20;
    private const int MaxUrlReadBytes = 64 << 10;

    public ClipboardReadResult ReadInto(CaptureService service)
    {
        ArgumentNullException.ThrowIfNull(service);
        var facts = new ClipboardFacts();

        using var scope = ClipboardScope.OpenWithRetry();
        if (!scope.IsOpen)
        {
            return new ClipboardReadResult(false, null, facts, "could not open the clipboard");
        }

        facts = ReadFacts();
        var outcome = service.Accept(facts, () => ReadPayload(facts));
        return new ClipboardReadResult(true, outcome, facts, null);
    }

    /// <summary>Cheap check: does the clipboard hold something this program would store?</summary>
    public static bool HasStorableFormat()
    {
        if (NativeMethods.IsClipboardFormatAvailable(NativeMethods.CF_HDROP)) return true;
        if (NativeMethods.IsClipboardFormatAvailable(NativeMethods.CF_UNICODETEXT)) return true;
        if (NativeMethods.IsClipboardFormatAvailable(NativeMethods.CF_DIB)) return true;
        if (NativeMethods.IsClipboardFormatAvailable(NativeMethods.CF_DIBV5)) return true;
        if (NativeMethods.IsClipboardFormatAvailable(ClipboardFormats.Png)) return true;
        if (NativeMethods.IsClipboardFormatAvailable(ClipboardFormats.HtmlFormat)) return true;
        if (NativeMethods.IsClipboardFormatAvailable(ClipboardFormats.Url)) return true;
        return false;
    }

    private static ClipboardFacts ReadFacts()
    {
        var facts = new ClipboardFacts
        {
            HasExcludeFromMonitor = NativeMethods.IsClipboardFormatAvailable(ClipboardFormats.ExcludeFromMonitor),
            HasViewerIgnore = NativeMethods.IsClipboardFormatAvailable(ClipboardFormats.ViewerIgnore),
        };

        if (TryReadDword(ClipboardFormats.CanIncludeInHistory, out uint history)) facts = facts with { CanIncludeInHistory = history };
        if (TryReadDword(ClipboardFormats.CanUploadToCloud, out uint cloud)) facts = facts with { CanUploadToCloud = cloud };

        var (exe, path) = ProcessNames.OwnerOfClipboard();
        return facts with { SourceExe = exe, SourcePath = path };
    }

    private static bool TryReadDword(uint format, out uint value)
    {
        value = 0;
        var bytes = ReadFormatBytes(format, 64);
        if (bytes.Length < sizeof(uint)) return false;
        value = BitConverter.ToUInt32(bytes, 0);
        return true;
    }

    private static CapturedItem? ReadPayload(ClipboardFacts facts)
    {
        var item = new CapturedItem { SourceExe = facts.SourceExe, SourcePath = facts.SourcePath };

        // Richest form first: files, then an image, then rich text, then a URL, then
        // plain text (section 7.5).
        if (NativeMethods.IsClipboardFormatAvailable(NativeMethods.CF_HDROP))
        {
            var raw = ReadFormatBytes(NativeMethods.CF_HDROP, MaxRawReadBytes);
            var parsed = DropFiles.Parse(raw, CaptureLimits.MaxPaths);
            if (parsed.Ok)
            {
                item.Kind = ItemKind.Files;
                item.Files.AddRange(parsed.Paths);
                item.Truncated = parsed.Truncated;
            }
        }

        if (item.Kind == ItemKind.Text && TryReadImage(item))
        {
            // TryReadImage filled the item.
        }

        if (item.Kind == ItemKind.Text && NativeMethods.IsClipboardFormatAvailable(ClipboardFormats.HtmlFormat))
        {
            var raw = ReadFormatBytes(ClipboardFormats.HtmlFormat, CaptureLimits.MaxHtmlBytes);
            if (raw.Length > 0)
            {
                var fragment = HtmlFormat.Extract(raw);
                if (fragment.Ok && fragment.PlainText.Length > 0)
                {
                    item.Kind = ItemKind.Html;
                    item.Body = fragment.PlainText;
                    item.RawHtml = HtmlFormat.Build(fragment.Html, HtmlFormat.Parse(raw).SourceUrl);
                }
            }
        }

        if (item.Kind == ItemKind.Text && NativeMethods.IsClipboardFormatAvailable(ClipboardFormats.Url))
        {
            var raw = ReadFormatBytes(ClipboardFormats.Url, MaxUrlReadBytes);
            string url = DecodeUtf16(raw);
            if (url.Length > 0)
            {
                item.Kind = ItemKind.Url;
                item.Body = url;
            }
        }

        if (item.Kind == ItemKind.Text && NativeMethods.IsClipboardFormatAvailable(NativeMethods.CF_UNICODETEXT))
        {
            var raw = ReadFormatBytes(NativeMethods.CF_UNICODETEXT, MaxTextReadBytes);
            string text = DecodeUtf16(raw);
            if (text.Length > 0)
            {
                item.Kind = ItemKind.Text;
                item.Body = text;
            }
        }

        if (item.Body.Length == 0 && item.Files.Count == 0 && item.ImagePng is null) return null;

        ItemCaps.Apply(item);
        item.Preview = Preview.Build(item.Kind, item.Body, item.Files);
        return item;
    }

    private static bool TryReadImage(CapturedItem item)
    {
        if (NativeMethods.IsClipboardFormatAvailable(ClipboardFormats.Png))
        {
            var png = ReadFormatBytes(ClipboardFormats.Png, CaptureLimits.MaxImageBytes);
            if (png.Length > 0)
            {
                var encoded = DibImage.FromPng(png);
                if (encoded is not null)
                {
                    Apply(item, encoded);
                    return true;
                }
            }
        }

        uint dibFormat = NativeMethods.IsClipboardFormatAvailable(NativeMethods.CF_DIBV5)
            ? NativeMethods.CF_DIBV5
            : NativeMethods.CF_DIB;
        if (!NativeMethods.IsClipboardFormatAvailable(dibFormat)) return false;

        var dib = ReadFormatBytes(dibFormat, CaptureLimits.MaxImageBytes);
        var result = DibImage.TryEncode(dib);
        if (result is null) return false;
        Apply(item, result);
        return true;
    }

    private static void Apply(CapturedItem item, DibImage.Encoded encoded)
    {
        item.Kind = ItemKind.Image;
        item.ImagePng = encoded.Png;
        item.ImageWidth = encoded.Width;
        item.ImageHeight = encoded.Height;
        item.Thumb = encoded.Thumbnail;
        item.Body = string.Empty;
    }

    private static byte[] ReadFormatBytes(uint format, int cap)
    {
        IntPtr handle = NativeMethods.GetClipboardData(format);
        if (handle == IntPtr.Zero) return Array.Empty<byte>();
        ulong size = NativeMethods.GlobalSize(handle).ToUInt64();
        if (size == 0 || size > (ulong)cap) return Array.Empty<byte>();
        IntPtr pointer = NativeMethods.GlobalLock(handle);
        if (pointer == IntPtr.Zero) return Array.Empty<byte>();
        try
        {
            var bytes = new byte[size];
            Marshal.Copy(pointer, bytes, 0, (int)size);
            return bytes;
        }
        finally
        {
            NativeMethods.GlobalUnlock(handle);
        }
    }

    private static string DecodeUtf16(byte[] raw)
    {
        if (raw.Length < 2) return string.Empty;
        int length = 0;
        while (length + 1 < raw.Length && !(raw[length] == 0 && raw[length + 1] == 0)) length += 2;
        return length == 0 ? string.Empty : Encoding.Unicode.GetString(raw, 0, length);
    }
}
