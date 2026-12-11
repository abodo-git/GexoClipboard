namespace GexoClipboard.Platform;

/// <summary>
/// The clipboard is one shared resource: only one process can have it open at a
/// time, and a program that holds it open would otherwise stall the caller forever.
/// The retries are bounded to about half a second in total (section 7.4).
/// </summary>
internal sealed class ClipboardScope : IDisposable
{
    private bool _open;

    private ClipboardScope(bool open) => _open = open;

    public static ClipboardScope OpenWithRetry()
    {
        for (int attempt = 0; attempt < 12; attempt++)
        {
            if (NativeMethods.OpenClipboard(IntPtr.Zero)) return new ClipboardScope(true);
            Thread.Sleep(15 + attempt * 5);
        }
        return new ClipboardScope(false);
    }

    public bool IsOpen => _open;

    public void Dispose()
    {
        if (!_open) return;
        _open = false;
        NativeMethods.CloseClipboard();
    }
}
