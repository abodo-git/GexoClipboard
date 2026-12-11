# GexoClip hotkey experiment
#
# One command, no install, no SDK: this script compiles a little C# in memory and
# reports which way this machine lets a program take Win+V.
#
#   powershell -ExecutionPolicy Bypass -File .\tools\hotkey-experiment.ps1
#
# What it tests, in order:
#   1. whether RegisterHotKey accepts Win+V with Windows clipboard history as it is now
#   2. the same again with Windows clipboard history off (it asks you to toggle it)
#   3. whether a low-level keyboard hook sees Win+V, and whether swallowing it
#      stops the Windows clipboard panel from opening
#   4. the same while an elevated window (Task Manager) has focus
#   5. whether RegisterHotKey accepts the fallback binding, Ctrl+Alt+V
#
# It changes nothing on the machine. It writes hotkey-report.txt next to itself so
# you can send the result back.

[CmdletBinding()]
param(
    [string]$OutFile = (Join-Path $PSScriptRoot 'hotkey-report.txt')
)

$ErrorActionPreference = 'Stop'

$source = @'
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

public static class GxHotkeyExperiment
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_HOTKEY = 0x0312;
    private const uint PM_REMOVE = 0x0001;

    private const uint MOD_ALT = 0x0001;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_WIN = 0x0008;
    private const uint MOD_NOREPEAT = 0x4000;

    private const int VK_V = 0x56;
    private const int VK_LWIN = 0x5B;
    private const int VK_RWIN = 0x5C;

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    public struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int ptX;
        public int ptY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern bool PeekMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax, uint wRemoveMsg);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref MSG lpMsg);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr GetModuleHandle(string lpModuleName);

    private static IntPtr hook = IntPtr.Zero;
    private static LowLevelKeyboardProc hookProc;   // kept alive: the OS holds a raw pointer
    private static bool swallow = false;
    private static int sawWinV = 0;
    private static int swallowed = 0;
    private static int hotkeyMessages = 0;
    private static string lastForeground = "";
    private static int lastHotkeyModifiers = 0;

    public static string Build()
    {
        // 10.0.22631 style, from the registry, because Environment.OSVersion lies on 11.
        try
        {
            using (var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
            {
                object build = key.GetValue("CurrentBuildNumber");
                object product = key.GetValue("ProductName");
                object display = key.GetValue("DisplayVersion");
                return string.Format("{0} build {1} ({2})", product, build, display);
            }
        }
        catch (Exception error)
        {
            return "unknown (" + error.Message + ")";
        }
    }

    public static string ClipboardHistory()
    {
        try
        {
            using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Clipboard"))
            {
                if (key == null) return "off (key missing)";
                object value = key.GetValue("EnableClipboardHistory");
                if (value == null) return "off (not set)";
                return Convert.ToInt32(value) != 0 ? "on" : "off";
            }
        }
        catch (Exception error)
        {
            return "unknown (" + error.Message + ")";
        }
    }

    public static string TryRegisterWinV()
    {
        return TryRegister(MOD_WIN | MOD_NOREPEAT, VK_V);
    }

    public static string TryRegisterFallback()
    {
        return TryRegister(MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_V);
    }

    private static string TryRegister(uint modifiers, uint key)
    {
        const int id = 0x4743;
        try
        {
            if (RegisterHotKey(IntPtr.Zero, id, modifiers, key)) return "ok";
            int code = Marshal.GetLastWin32Error();
            return "failed:" + code + " (" + DescribeHotkeyError(code) + ")";
        }
        finally
        {
            UnregisterHotKey(IntPtr.Zero, id);
        }
    }

    private static string DescribeHotkeyError(int code)
    {
        // 1409 is ERROR_HOTKEY_ALREADY_REGISTERED.
        if (code == 1409) return "already registered by another program, usually the shell";
        if (code == 5) return "access denied";
        return "see Win32 error " + code;
    }

    public static string StartHook(bool shouldSwallow)
    {
        swallow = shouldSwallow;
        sawWinV = 0;
        swallowed = 0;
        lastForeground = "";
        hookProc = HookCallback;
        IntPtr module = GetModuleHandle(null);
        hook = SetWindowsHookEx(WH_KEYBOARD_LL, hookProc, module, 0);
        if (hook == IntPtr.Zero)
        {
            int code = Marshal.GetLastWin32Error();
            return "failed:" + code;
        }
        return "ok";
    }

    public static void StopHook()
    {
        if (hook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(hook);
            hook = IntPtr.Zero;
        }
        hookProc = null;
    }

    private static IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int message = wParam.ToInt32();
            if (message == WM_KEYDOWN || message == WM_SYSKEYDOWN)
            {
                KBDLLHOOKSTRUCT data = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
                bool winDown = (GetAsyncKeyState(VK_LWIN) & 0x8000) != 0
                            || (GetAsyncKeyState(VK_RWIN) & 0x8000) != 0;
                if (data.vkCode == VK_V && winDown)
                {
                    sawWinV++;
                    lastForeground = ForegroundProcess();
                    if (swallow)
                    {
                        swallowed++;
                        return (IntPtr)1;   // swallow: the shell never sees it
                    }
                }
            }
        }
        return CallNextHookEx(hook, nCode, wParam, lParam);
    }

    private static string ForegroundProcess()
    {
        try
        {
            IntPtr window = GetForegroundWindow();
            uint pid;
            GetWindowThreadProcessId(window, out pid);
            if (pid == 0) return "unknown";
            using (Process process = Process.GetProcessById((int)pid))
            {
                return process.ProcessName;
            }
        }
        catch (Exception)
        {
            return "unknown";
        }
    }

    public static void Pump(int seconds)
    {
        DateTime end = DateTime.UtcNow.AddSeconds(seconds);
        MSG message;
        while (DateTime.UtcNow < end)
        {
            while (PeekMessage(out message, IntPtr.Zero, 0, 0, PM_REMOVE))
            {
                if (message.message == WM_HOTKEY)
                {
                    hotkeyMessages++;
                    lastHotkeyModifiers = message.wParam.ToInt32();
                }
                TranslateMessage(ref message);
                DispatchMessage(ref message);
            }
            Thread.Sleep(10);
        }
    }

    public static int SawWinV() { return sawWinV; }

    public static int Swallowed() { return swallowed; }

    public static int HotkeyMessages() { return hotkeyMessages; }

    public static string LastForeground() { return lastForeground; }

    public static void ResetCounters()
    {
        sawWinV = 0;
        swallowed = 0;
        hotkeyMessages = 0;
        lastForeground = "";
    }
}
'@

Add-Type -TypeDefinition $source -Language CSharp

function Write-Line {
    param([string]$Text)
    Write-Host $Text
    $script:report.Add($Text) | Out-Null
}

function Ask-YesNo {
    param([string]$Question)
    while ($true) {
        $answer = Read-Host "$Question [y/n]"
        if ($answer -match '^(y|yes)$') { return $true }
        if ($answer -match '^(n|no)$') { return $false }
    }
}

$script:report = New-Object System.Collections.Generic.List[string]

Write-Host ''
Write-Host 'GexoClip hotkey experiment' -ForegroundColor Cyan
Write-Host 'Nothing on this machine is changed. Answer the two questions when asked.' -ForegroundColor Gray
Write-Host ''

Write-Line ("windows=" + [GxHotkeyExperiment]::Build())
Write-Line ("clipboard_history=" + [GxHotkeyExperiment]::ClipboardHistory())
Write-Line ("register_win_v=" + [GxHotkeyExperiment]::TryRegisterWinV())
Write-Line ("register_fallback_ctrl_alt_v=" + [GxHotkeyExperiment]::TryRegisterFallback())

# --- Step 1: the hook, passing Win+V through -------------------------------
Write-Host ''
Write-Host 'Step 1 of 3: the keyboard hook, letting Win+V through.' -ForegroundColor Cyan
Write-Host 'Open Notepad, click into it, then press Win+V three times.' -ForegroundColor Gray
Read-Host 'Press Enter when you are ready'

$start = [GxHotkeyExperiment]::StartHook($false)
Write-Line ("hook_install=" + $start)
if ($start -eq 'ok') {
    [GxHotkeyExperiment]::Pump(20)
    [GxHotkeyExperiment]::StopHook()
    Write-Line ("hook_saw_win_v=" + [GxHotkeyExperiment]::SawWinV())
    Write-Line ("hook_foreground_at_press=" + [GxHotkeyExperiment]::LastForeground())
    $panel = Ask-YesNo 'Did the Windows clipboard history panel appear at least once?'
    Write-Line ("windows_panel_opened_pass_through=" + $panel)
}

# --- Step 2: the hook, swallowing Win+V ------------------------------------
Write-Host ''
Write-Host 'Step 2 of 3: the keyboard hook, swallowing Win+V.' -ForegroundColor Cyan
Write-Host 'Click into Notepad again, then press Win+V three times.' -ForegroundColor Gray
Read-Host 'Press Enter when you are ready'

$start = [GxHotkeyExperiment]::StartHook($true)
Write-Line ("hook_install_swallow=" + $start)
if ($start -eq 'ok') {
    [GxHotkeyExperiment]::Pump(20)
    [GxHotkeyExperiment]::StopHook()
    Write-Line ("hook_swallowed=" + [GxHotkeyExperiment]::Swallowed())
    $panel = Ask-YesNo 'Did the Windows clipboard history panel appear this time?'
    Write-Line ("windows_panel_opened_swallowed=" + $panel)
}

# --- Step 3: the hook while an elevated window has focus ------------------
Write-Host ''
Write-Host 'Step 3 of 3: the hook while an elevated window has focus.' -ForegroundColor Cyan
Write-Host 'Open Task Manager, click into it, then press Win+V twice.' -ForegroundColor Gray
Read-Host 'Press Enter when you are ready'

$start = [GxHotkeyExperiment]::StartHook($true)
if ($start -eq 'ok') {
    [GxHotkeyExperiment]::Pump(20)
    [GxHotkeyExperiment]::StopHook()
    Write-Line ("hook_saw_win_v_elevated=" + [GxHotkeyExperiment]::SawWinV())
    Write-Line ("hook_foreground_elevated=" + [GxHotkeyExperiment]::LastForeground())
}

# --- Verdict --------------------------------------------------------------
$registerWinV = ($script:report -match '^register_win_v=ok$').Count -gt 0
$hookInstalled = ($script:report -match '^hook_install=ok$').Count -gt 0
$hookSaw = $false
$sawLine = $script:report | Where-Object { $_ -like 'hook_saw_win_v=*' } | Select-Object -First 1
if ($sawLine) {
    $count = [int]($sawLine -replace 'hook_saw_win_v=', '')
    $hookSaw = $count -gt 0
}

if ($registerWinV -and $hookSaw) {
    $verdict = 'register_or_hook: Win+V is free here, RegisterHotKey is enough'
} elseif ($hookInstalled -and $hookSaw) {
    $verdict = 'hook: Win+V needs the low-level hook on this machine'
} elseif ($hookInstalled) {
    $verdict = 'fallback: the hook installs but never sees Win+V, ship the fallback binding'
} else {
    $verdict = 'fallback: no route to Win+V on this machine, ship the fallback binding'
}
Write-Line ("verdict=" + $verdict)

$script:report | Set-Content -Path $OutFile -Encoding UTF8
Write-Host ''
Write-Host "Report written to $OutFile" -ForegroundColor Green
Write-Host 'Send that file back, or paste its contents.' -ForegroundColor Gray
