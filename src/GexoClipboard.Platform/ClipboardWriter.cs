using System.IO;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace GexoClipboard.Platform;

/// <summary>
/// The process that owns the clipboard, which is what the per-application ignore list
/// matches on. A program can set the clipboard and exit, in which case there is no
/// owner and the source stays unknown.
/// </summary>
public static class ProcessNames
{
    public static (string Exe, string Path) OwnerOfClipboard()
    {
        IntPtr owner = NativeMethods.GetClipboardOwner();
        if (owner == IntPtr.Zero) return (string.Empty, string.Empty);

        NativeMethods.GetWindowThreadProcessId(owner, out uint pid);
        if (pid == 0) return (string.Empty, string.Empty);

        IntPtr process = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (process == IntPtr.Zero) return (string.Empty, string.Empty);

        try
        {
            var buffer = new StringBuilder(1024);
            uint size = (uint)buffer.Capacity;
            if (!NativeMethods.QueryFullProcessImageNameW(process, 0, buffer, ref size) || size == 0)
            {
                return (string.Empty, string.Empty);
            }
            string path = buffer.ToString(0, (int)size);
            return (Normalize(path), path);
        }
        finally
        {
            NativeMethods.CloseHandle(process);
        }
    }

    /// <summary>Lowercased executable name, which is what the ignore list stores.</summary>
    public static string Normalize(string? path)
    {
        if (string.IsNullOrEmpty(path)) return string.Empty;
        int cut = path.LastIndexOfAny(new[] { '\\', '/' });
        string name = cut < 0 ? path : path[(cut + 1)..];
        return name.ToLowerInvariant();
    }
}

public sealed record ClipboardWriteResult(bool Ok, uint SequenceNumber, string? Error);

/// <summary>
/// Puts an item back on the clipboard. Copy only: nothing is typed into another
/// application, and the sequence number is returned so the listener can recognise
/// its own write (section 7.7).
/// </summary>
public static class ClipboardWriter
{
    public static ClipboardWriteResult SetText(string text)
    {
        byte[] bytes = Encoding.Unicode.GetBytes(text + "\0");
        return Write(scope => PutBytes(NativeMethods.CF_UNICODETEXT, bytes));
    }

    public static ClipboardWriteResult SetHtml(string fragmentHtml, string? sourceUrl)
    {
        string buffer = Core.HtmlFormat.Build(fragmentHtml, sourceUrl);
        string plain = Core.HtmlFormat.ToPlainText(fragmentHtml);
        byte[] htmlBytes = Encoding.UTF8.GetBytes(buffer);
        byte[] plainBytes = Encoding.Unicode.GetBytes(plain + "\0");
        return Write(scope =>
        {
            if (!PutBytes(ClipboardFormats.HtmlFormat, htmlBytes)) return false;
            if (plain.Length > 0) PutBytes(NativeMethods.CF_UNICODETEXT, plainBytes);
            return true;
        });
    }

    public static ClipboardWriteResult SetFiles(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return new ClipboardWriteResult(false, 0, "no paths to put on the clipboard");
        byte[] buffer = BuildDropFiles(paths);
        return Write(scope => PutBytes(NativeMethods.CF_HDROP, buffer));
    }

    /// <summary>Puts a stored PNG back as PNG and as a bitmap, so every target takes it.</summary>
    public static ClipboardWriteResult SetImage(byte[] png)
    {
        var decoded = DibImage.FromPng(png);
        if (decoded is null) return new ClipboardWriteResult(false, 0, "the stored image could not be decoded");
        byte[] dib = DibImage.ToDib(decoded);
        return Write(scope =>
        {
            bool pngOk = PutBytes(ClipboardFormats.Png, png);
            bool dibOk = PutBytes(NativeMethods.CF_DIB, dib);
            return pngOk || dibOk;
        });
    }

    /// <summary>
    /// Test fixture, not product code: puts text on the clipboard the way a password
    /// manager does, with the exclusion flags set before the text so nothing can read
    /// the secret unflagged. The probe and the flag tests use this to drive a real
    /// clipboard.
    /// </summary>
    public static ClipboardWriteResult SetTextWithExclusionFlags(
        string text,
        bool excludeFromMonitor = true,
        bool canIncludeInHistoryZero = true,
        bool canUploadToCloudZero = true,
        bool viewerIgnore = false)
    {
        byte[] zero = BitConverter.GetBytes(0u);
        byte[] bytes = Encoding.Unicode.GetBytes(text + "\0");
        return Write(scope =>
        {
            if (excludeFromMonitor && !PutBytes(ClipboardFormats.ExcludeFromMonitor, zero)) return false;
            if (canIncludeInHistoryZero && !PutBytes(ClipboardFormats.CanIncludeInHistory, zero)) return false;
            if (canUploadToCloudZero && !PutBytes(ClipboardFormats.CanUploadToCloud, zero)) return false;
            if (viewerIgnore && !PutBytes(ClipboardFormats.ViewerIgnore, zero)) return false;
            return PutBytes(NativeMethods.CF_UNICODETEXT, bytes);
        });
    }

    /// <summary>
    /// Test fixture, not product code: puts a picture on the clipboard the way a program
    /// that means to be private would, with the exclusion flags set before the picture.
    /// </summary>
    public static ClipboardWriteResult SetImageWithExclusionFlags(
        byte[] png,
        bool excludeFromMonitor = true,
        bool canIncludeInHistoryZero = true,
        bool canUploadToCloudZero = true,
        bool viewerIgnore = true)
    {
        var decoded = DibImage.FromPng(png);
        if (decoded is null) return new ClipboardWriteResult(false, 0, "the test picture could not be decoded");
        byte[] dib = DibImage.ToDib(decoded);
        byte[] zero = BitConverter.GetBytes(0u);
        return Write(scope =>
        {
            if (excludeFromMonitor && !PutBytes(ClipboardFormats.ExcludeFromMonitor, zero)) return false;
            if (canIncludeInHistoryZero && !PutBytes(ClipboardFormats.CanIncludeInHistory, zero)) return false;
            if (canUploadToCloudZero && !PutBytes(ClipboardFormats.CanUploadToCloud, zero)) return false;
            if (viewerIgnore && !PutBytes(ClipboardFormats.ViewerIgnore, zero)) return false;
            bool pngOk = PutBytes(ClipboardFormats.Png, png);
            bool dibOk = PutBytes(NativeMethods.CF_DIB, dib);
            return pngOk || dibOk;
        });
    }

    public static uint CurrentSequenceNumber() => NativeMethods.GetClipboardSequenceNumber();

    [ThreadStatic] private static IntPtr _ownerWindow;
    private static NativeMethods.WndProc? _ownerProc;
    private static bool _ownerClassRegistered;
    private static readonly object OwnerClassGate = new();

    /// <summary>
    /// A hidden message-only window for the thread that is writing. It makes this process the
    /// clipboard's owner, which is what the ignore list matches on; a copy made with no owner
    /// window belongs to nobody and no list can catch it.
    /// </summary>
    private static IntPtr OwnerWindow()
    {
        if (_ownerWindow != IntPtr.Zero) return _ownerWindow;

        lock (OwnerClassGate)
        {
            if (!_ownerClassRegistered)
            {
                _ownerProc = (window, message, wParam, lParam) => NativeMethods.DefWindowProcW(window, message, wParam, lParam);
                var windowClass = new NativeMethods.WNDCLASSEX
                {
                    cbSize = (uint)Marshal.SizeOf<NativeMethods.WNDCLASSEX>(),
                    lpfnWndProc = _ownerProc,
                    hInstance = NativeMethods.GetModuleHandleW(null),
                    lpszClassName = "GexoClipboardClipboardOwner",
                };
                NativeMethods.RegisterClassExW(ref windowClass);
                _ownerClassRegistered = true;
            }
        }

        _ownerWindow = NativeMethods.CreateWindowExW(0, "GexoClipboardClipboardOwner", "GexoClipboard clipboard owner", 0,
            0, 0, 0, 0, NativeMethods.HWND_MESSAGE, IntPtr.Zero, NativeMethods.GetModuleHandleW(null), IntPtr.Zero);
        return _ownerWindow;
    }

    private static ClipboardWriteResult Write(Func<ClipboardScope, bool> fill)
    {
        using var scope = ClipboardScope.OpenWithRetry(OwnerWindow());
        if (!scope.IsOpen) return new ClipboardWriteResult(false, 0, "could not open the clipboard");
        NativeMethods.EmptyClipboard();
        bool ok = fill(scope);
        return ok
            ? new ClipboardWriteResult(true, NativeMethods.GetClipboardSequenceNumber(), null)
            : new ClipboardWriteResult(false, NativeMethods.GetClipboardSequenceNumber(), "could not put the data on the clipboard");
    }

    private static bool PutBytes(uint format, byte[] bytes)
    {
        if (bytes.Length == 0) return false;
        IntPtr block = NativeMethods.GlobalAlloc(NativeMethods.GMEM_MOVEABLE, (UIntPtr)bytes.Length);
        if (block == IntPtr.Zero) return false;
        IntPtr target = NativeMethods.GlobalLock(block);
        if (target == IntPtr.Zero)
        {
            NativeMethods.GlobalFree(block);
            return false;
        }
        try
        {
            Marshal.Copy(bytes, 0, target, bytes.Length);
        }
        finally
        {
            NativeMethods.GlobalUnlock(block);
        }
        if (NativeMethods.SetClipboardData(format, block) == IntPtr.Zero)
        {
            NativeMethods.GlobalFree(block);
            return false;
        }
        return true;
    }

    private static byte[] BuildDropFiles(IReadOnlyList<string> paths)
    {
        using var stream = new MemoryStream();
        var header = new byte[20];
        BitConverter.GetBytes(20).CopyTo(header, 0);   // pFiles
        BitConverter.GetBytes(1).CopyTo(header, 16);   // fWide
        stream.Write(header);
        foreach (string path in paths)
        {
            stream.Write(Encoding.Unicode.GetBytes(path));
            stream.Write(new byte[2]);
        }
        stream.Write(new byte[2]);
        return stream.ToArray();
    }
}
