using System.Threading;
namespace GexoClipboard.Platform;

/// <summary>
/// Remembers the window that had focus before the palette opened, and puts it back
/// afterwards. A palette that takes focus and leaves it nowhere is worse than no
/// palette (section 9.1).
/// </summary>
public sealed class FocusMemory
{
    private IntPtr _previous = IntPtr.Zero;

    public IntPtr Previous => _previous;

    public bool HasPrevious => _previous != IntPtr.Zero && NativeMethods.IsWindow(_previous);

    /// <summary>Called just before the palette takes focus.</summary>
    public void Remember()
    {
        IntPtr current = NativeMethods.GetForegroundWindow();
        if (current != IntPtr.Zero && NativeMethods.IsWindow(current)) _previous = current;
    }

    /// <summary>
    /// Called after the palette closes. Windows grants the foreground change to the
    /// process that received the last input, which is the hotkey, so this normally
    /// works; the retry covers the moment the palette is still closing.
    /// </summary>
    public bool Restore(int attempts = 3, int waitMs = 40)
    {
        if (!HasPrevious) return false;

        for (int attempt = 0; attempt < attempts; attempt++)
        {
            if (NativeMethods.SetForegroundWindow(_previous)) return true;
            Thread.Sleep(waitMs);
        }
        return NativeMethods.GetForegroundWindow() == _previous;
    }

    /// <summary>The window with focus right now, for the harness and for tests.</summary>
    public static IntPtr Foreground() => NativeMethods.GetForegroundWindow();

    public static string TitleOf(IntPtr window)
    {
        if (window == IntPtr.Zero) return string.Empty;
        var buffer = new System.Text.StringBuilder(256);
        NativeMethods.GetWindowTextW(window, buffer, buffer.Capacity);
        return buffer.ToString();
    }
}
