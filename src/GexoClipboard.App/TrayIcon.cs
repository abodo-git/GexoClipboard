using System;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using GexoClipboard.Platform;

namespace GexoClipboard.App;

/// <summary>
/// The tray icon, through Shell_NotifyIcon: left click opens the palette, right click
/// gives the menu (section 9.3). No third-party tray library, so the dependency list
/// stays what the plan says it is.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private const uint TrayId = 1;
    private const uint CallbackMessage = NativeMethods.WM_APP + 30;
    private const int CommandOpen = 1;
    private const int CommandPause = 2;
    private const int CommandSettings = 3;
    private const int CommandQuit = 4;

    private readonly Action _open;
    private readonly Action _settings;
    private readonly Action _togglePause;
    private readonly Action _quit;
    private readonly HwndSource _source;
    private bool _added;

    public TrayIcon(Action open, Action settings, Action togglePause, Action quit)
    {
        _open = open;
        _settings = settings;
        _togglePause = togglePause;
        _quit = quit;

        var parameters = new HwndSourceParameters("GexoClipboardTray")
        {
            WindowStyle = 0,
            ParentWindow = NativeMethods.HWND_MESSAGE,
            Width = 0,
            Height = 0,
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);
    }

    public void Show(string hotkey, bool paused)
    {
        var data = BuildData(hotkey, paused);
        _added = NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_ADD, ref data);
    }

    public void Update(string hotkey, bool paused)
    {
        if (!_added) return;
        var data = BuildData(hotkey, paused);
        NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_MODIFY, ref data);
    }

    public void Dispose()
    {
        if (_added)
        {
            var data = BuildData(string.Empty, false);
            NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_DELETE, ref data);
            _added = false;
        }
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }

    private NativeMethods.NOTIFYICONDATA BuildData(string hotkey, bool paused)
    {
        string tip = paused
            ? "GexoClipboard - capture paused"
            : $"GexoClipboard - {hotkey}";
        if (tip.Length > 120) tip = tip[..120];

        return new NativeMethods.NOTIFYICONDATA
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.NOTIFYICONDATA>(),
            hWnd = _source.Handle,
            uID = TrayId,
            uFlags = NativeMethods.NIF_MESSAGE | NativeMethods.NIF_ICON | NativeMethods.NIF_TIP,
            uCallbackMessage = CallbackMessage,
            hIcon = NativeMethods.LoadIconW(IntPtr.Zero, (IntPtr)32512),   // IDI_APPLICATION
            szTip = tip,
            szInfo = string.Empty,
            szInfoTitle = string.Empty,
        };
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if ((uint)msg != CallbackMessage) return IntPtr.Zero;

        uint mouse = (uint)lParam.ToInt64();
        if (mouse == NativeMethods.WM_LBUTTONUP)
        {
            _open();
            handled = true;
        }
        else if (mouse == NativeMethods.WM_RBUTTONUP)
        {
            ShowMenu();
            handled = true;
        }
        return IntPtr.Zero;
    }

    private void ShowMenu()
    {
        IntPtr menu = NativeMethods.CreatePopupMenu();
        if (menu == IntPtr.Zero) return;
        try
        {
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_STRING, (IntPtr)CommandOpen, "Open palette");
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_STRING, (IntPtr)CommandPause, "Pause capture");
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_SEPARATOR, IntPtr.Zero, null);
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_STRING, (IntPtr)CommandSettings, "Settings");
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_SEPARATOR, IntPtr.Zero, null);
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_STRING, (IntPtr)CommandQuit, "Quit");

            NativeMethods.GetCursorPos(out var point);
            NativeMethods.SetForegroundWindow(_source.Handle);
            int command = NativeMethods.TrackPopupMenu(menu,
                NativeMethods.TPM_RIGHTBUTTON | NativeMethods.TPM_RETURNCMD,
                point.X, point.Y, 0, _source.Handle, IntPtr.Zero);

            switch (command)
            {
                case CommandOpen: _open(); break;
                case CommandPause: _togglePause(); break;
                case CommandSettings: _settings(); break;
                case CommandQuit: _quit(); break;
            }
        }
        finally
        {
            NativeMethods.DestroyMenu(menu);
        }
    }
}
