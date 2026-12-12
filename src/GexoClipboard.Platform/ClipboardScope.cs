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

    /// <summary>
    /// Opens the clipboard. Pass an owner window when this process is about to put something
    /// on it: the window becomes the clipboard's owner, which is what the per-application
    /// ignore list matches on. With no owner the copy is anonymous and no list can catch it.
    /// </summary>
    public static ClipboardScope OpenWithRetry(IntPtr owner = default)
    {
        for (int attempt = 0; attempt < 12; attempt++)
        {
            if (NativeMethods.OpenClipboard(owner)) return new ClipboardScope(true);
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
