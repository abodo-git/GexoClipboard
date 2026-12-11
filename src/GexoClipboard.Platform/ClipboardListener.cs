using System.Threading;
using System.Diagnostics;

namespace GexoClipboard.Platform;

/// <summary>
/// Owns the message-only window that receives <c>WM_CLIPBOARDUPDATE</c>, on its own
/// thread. The handler runs there and must return immediately: Windows coalesces
/// clipboard updates for a window whose message loop is busy, so anything slow here
/// loses copies. <see cref="ClipboardCapture"/> does the slow work elsewhere.
/// </summary>
public sealed class ClipboardListener : IDisposable
{
    private const uint StopMessage = NativeMethods.WM_APP + 17;
    private const string ClassName = "GexoClipboardListenerWindow";

    private readonly object _gate = new();
    private NativeMethods.WndProc? _windowProc;   // kept alive: the OS holds the pointer
    private Thread? _thread;
    private IntPtr _window = IntPtr.Zero;
    private string? _startError;
    private bool _running;

    /// <summary>Raised on the listener thread with the clipboard sequence number and a timestamp.</summary>
    public event Action<uint, long>? ClipboardUpdated;

    public bool Running => _running;

    public bool Start(out string? error)
    {
        lock (_gate)
        {
            if (_running)
            {
                error = null;
                return true;
            }

            _startError = null;
            using var started = new ManualResetEventSlim(false);
            _thread = new Thread(() => ThreadMain(started)) { IsBackground = true, Name = "clipboard-listener" };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
            started.Wait(TimeSpan.FromSeconds(5));

            if (_startError is not null)
            {
                error = _startError;
                return false;
            }
            error = null;
            return _running;
        }
    }

    public void Stop()
    {
        Thread? thread;
        lock (_gate)
        {
            thread = _thread;
            _thread = null;
            if (_window != IntPtr.Zero) NativeMethods.PostMessageW(_window, StopMessage, IntPtr.Zero, IntPtr.Zero);
        }
        thread?.Join(TimeSpan.FromSeconds(2));
        _running = false;
    }

    public void Dispose() => Stop();

    private void ThreadMain(ManualResetEventSlim started)
    {
        _windowProc = WindowProc;
        var windowClass = new NativeMethods.WNDCLASSEX
        {
            cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.WNDCLASSEX>(),
            lpfnWndProc = _windowProc,
            hInstance = NativeMethods.GetModuleHandleW(null),
            lpszClassName = ClassName,
        };

        if (NativeMethods.RegisterClassExW(ref windowClass) == 0 && System.Runtime.InteropServices.Marshal.GetLastWin32Error() != 1410)
        {
            _startError = "could not register the listener window class";
            started.Set();
            return;
        }

        _window = NativeMethods.CreateWindowExW(0, ClassName, "GexoClipboard listener", 0, 0, 0, 0, 0,
            NativeMethods.HWND_MESSAGE, IntPtr.Zero, windowClass.hInstance, IntPtr.Zero);
        if (_window == IntPtr.Zero)
        {
            _startError = "could not create the listener window";
            started.Set();
            return;
        }

        if (!NativeMethods.AddClipboardFormatListener(_window))
        {
            _startError = "AddClipboardFormatListener failed";
            NativeMethods.DestroyWindow(_window);
            _window = IntPtr.Zero;
            started.Set();
            return;
        }

        _running = true;
        started.Set();

        while (NativeMethods.GetMessageW(out var message, IntPtr.Zero, 0, 0) > 0)
        {
            NativeMethods.TranslateMessage(ref message);
            NativeMethods.DispatchMessageW(ref message);
        }

        NativeMethods.RemoveClipboardFormatListener(_window);
        NativeMethods.DestroyWindow(_window);
        _window = IntPtr.Zero;
        _running = false;
    }

    private IntPtr WindowProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (message == NativeMethods.WM_CLIPBOARDUPDATE)
        {
            uint sequence = NativeMethods.GetClipboardSequenceNumber();
            ClipboardUpdated?.Invoke(sequence, Stopwatch.GetTimestamp());
            return IntPtr.Zero;
        }
        if (message == StopMessage)
        {
            NativeMethods.PostQuitMessage(0);
            return IntPtr.Zero;
        }
        return NativeMethods.DefWindowProcW(window, message, wParam, lParam);
    }
}
