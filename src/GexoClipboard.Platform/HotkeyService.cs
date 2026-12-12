namespace GexoClipboard.Platform;

public enum HotkeyRegistrationState
{
    Registered = 0,
    Taken,      // another program, usually the shell, owns the combination
    Failed,     // refused for some other reason
}

public sealed record HotkeyRegistration(HotkeyRegistrationState State, int ErrorCode, string Message)
{
    public bool Ok => State == HotkeyRegistrationState.Registered;
}

/// <summary>What happened when a binding was armed, in the words the settings window shows.</summary>
public sealed record HotkeyArmResult(
    HotkeyBinding? Live,
    HotkeyBinding Requested,
    bool RequestedTaken,
    bool UsedFallback,
    string Message);

public interface IHotkeyRegistrar
{
    HotkeyRegistration TryRegister(HotkeyBinding binding);
    void Unregister();
}

/// <summary>
/// Arms the hotkey and keeps a working binding alive. The rule the plan promises
/// (section 9.2): a refused combination is named, and the previous binding keeps
/// working, so the palette is never left with no way in.
/// </summary>
public sealed class HotkeyService
{
    private readonly IHotkeyRegistrar _registrar;
    private readonly IReadOnlyList<HotkeyBinding> _fallbacks;
    private HotkeyBinding? _live;

    public HotkeyService(IHotkeyRegistrar registrar, IReadOnlyList<HotkeyBinding>? fallbacks = null)
    {
        _registrar = registrar ?? throw new ArgumentNullException(nameof(registrar));
        _fallbacks = fallbacks ?? new[] { HotkeyBinding.Default };
    }

    public HotkeyBinding? Live => _live;

    public event Action? Pressed;

    /// <summary>Called by the message loop when the registered combination arrives.</summary>
    public void RaisePressed() => Pressed?.Invoke();

    public HotkeyArmResult Arm(HotkeyBinding requested)
    {
        ArgumentNullException.ThrowIfNull(requested);

        var first = _registrar.TryRegister(requested);
        if (first.Ok)
        {
            _live = requested;
            return new HotkeyArmResult(requested, requested, false, false,
                $"{requested.Describe()} is armed.");
        }

        bool taken = first.State == HotkeyRegistrationState.Taken;
        var previous = _live;

        foreach (var fallback in _fallbacks)
        {
            if (fallback == requested) continue;
            var attempt = _registrar.TryRegister(fallback);
            if (attempt.Ok)
            {
                _live = fallback;
                string message = taken
                    ? $"{requested.Describe()} is already taken by another program ({first.Message}). Using {fallback.Describe()} instead."
                    : $"{requested.Describe()} could not be registered ({first.Message}). Using {fallback.Describe()} instead.";
                return new HotkeyArmResult(fallback, requested, taken, true, message);
            }
        }

        // Nothing armed. Keep the previous binding if there was one.
        if (previous is not null)
        {
            var restore = _registrar.TryRegister(previous);
            if (restore.Ok)
            {
                _live = previous;
                return new HotkeyArmResult(previous, requested, taken, true,
                    $"{requested.Describe()} is not available ({(taken ? "already taken" : first.Message)}). {previous.Describe()} is still working.");
            }
        }

        _live = null;
        return new HotkeyArmResult(null, requested, taken, true,
            $"{requested.Describe()} is not available ({(taken ? "already taken by another program" : first.Message)}), and no fallback could be registered either. Open the palette from the tray icon.");
    }
}

/// <summary>The real thing: <c>RegisterHotKey</c> against a hidden message window.</summary>
public sealed class Win32HotkeyRegistrar : IHotkeyRegistrar, IDisposable
{
    private const int HotkeyId = 0x4743;

    private readonly object _gate = new();
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new(false);
    private static int _instances;
    private readonly string _className = "GexoClipboardHotkeyWindow" + Interlocked.Increment(ref _instances).ToString(System.Globalization.CultureInfo.InvariantCulture);
    private NativeMethods.WndProc? _windowProc;
    private IntPtr _window = IntPtr.Zero;
    private string? _startError;
    private HotkeyBinding? _binding;
    private Func<HotkeyRegistration>? _pendingWork;
    private HotkeyRegistration? _pendingResult;
    private readonly ManualResetEventSlim _pendingDone = new(false);

    public Win32HotkeyRegistrar()
    {
        _thread = new Thread(ThreadMain) { IsBackground = true, Name = "hotkey-window" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        _ready.Wait(TimeSpan.FromSeconds(5));
    }

    /// <summary>Raised on the hotkey thread when the combination is pressed.</summary>
    public event Action? Pressed;

    public HotkeyRegistration TryRegister(HotkeyBinding binding)
    {
        if (_window == IntPtr.Zero)
        {
            return new HotkeyRegistration(HotkeyRegistrationState.Failed, 0, _startError ?? "the hotkey window is not available");
        }

        // RegisterHotKey has to be called on the thread that owns the window, because
        // WM_HOTKEY is posted to the thread that registered it. Registering from the UI
        // thread would send the message to a queue with no window proc on it, and the
        // palette would never open.
        return OnWindowThread(() =>
        {
            if (_binding is not null)
            {
                NativeMethods.UnregisterHotKey(_window, HotkeyId);
                _binding = null;
            }

            if (NativeMethods.RegisterHotKey(_window, HotkeyId, (uint)binding.Modifiers, binding.VirtualKey))
            {
                _binding = binding;
                return new HotkeyRegistration(HotkeyRegistrationState.Registered, 0, "registered");
            }

            int error = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
            // 1409 is ERROR_HOTKEY_ALREADY_REGISTERED. Anything else is the OS refusing
            // for its own reason, and is reported as it came.
            return error == 1409
                ? new HotkeyRegistration(HotkeyRegistrationState.Taken, error, "error 1409: another program already holds it")
                : new HotkeyRegistration(HotkeyRegistrationState.Failed, error, $"error {error}");
        });
    }

    private HotkeyRegistration OnWindowThread(Func<HotkeyRegistration> work)
    {
        lock (_gate)
        {
            if (_window == IntPtr.Zero)
            {
                return new HotkeyRegistration(HotkeyRegistrationState.Failed, 0, _startError ?? "the hotkey window is not available");
            }

            _pendingWork = work;
            _pendingDone.Reset();
            NativeMethods.PostMessageW(_window, NativeMethods.WM_APP + 20, IntPtr.Zero, IntPtr.Zero);
            if (!_pendingDone.Wait(TimeSpan.FromSeconds(3)))
            {
                _pendingWork = null;
                return new HotkeyRegistration(HotkeyRegistrationState.Failed, 0, "the hotkey thread did not answer in time");
            }

            _pendingWork = null;
            return _pendingResult ?? new HotkeyRegistration(HotkeyRegistrationState.Failed, 0, "the hotkey thread gave no answer");
        }
    }

    /// <summary>
    /// Test and measurement only: posts the WM_HOTKEY the OS would post, so the whole
    /// path from the message to the palette opening is the real one without synthesizing
    /// a keystroke into another application.
    /// </summary>
    public void SimulatePress()
    {
        if (_window != IntPtr.Zero) NativeMethods.PostMessageW(_window, 0x0312, (IntPtr)HotkeyId, IntPtr.Zero);
    }

    public void Unregister()
    {
        if (_window == IntPtr.Zero) return;
        OnWindowThread(() =>
        {
            if (_binding is not null)
            {
                NativeMethods.UnregisterHotKey(_window, HotkeyId);
                _binding = null;
            }
            return new HotkeyRegistration(HotkeyRegistrationState.Registered, 0, "unregistered");
        });
    }

    public void Dispose()
    {
        Unregister();
        if (_window != IntPtr.Zero) NativeMethods.PostMessageW(_window, NativeMethods.WM_APP + 19, IntPtr.Zero, IntPtr.Zero);
        _thread.Join(TimeSpan.FromSeconds(2));
    }

    private void ThreadMain()
    {
        _windowProc = WindowProc;
        var windowClass = new NativeMethods.WNDCLASSEX
        {
            cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.WNDCLASSEX>(),
            lpfnWndProc = _windowProc,
            hInstance = NativeMethods.GetModuleHandleW(null),
            lpszClassName = _className,
        };
        NativeMethods.RegisterClassExW(ref windowClass);

        _window = NativeMethods.CreateWindowExW(0, _className, "GexoClipboard hotkey", 0,
            0, 0, 0, 0, NativeMethods.HWND_MESSAGE, IntPtr.Zero, windowClass.hInstance, IntPtr.Zero);
        if (_window == IntPtr.Zero) _startError = "could not create the hotkey window";
        _ready.Set();

        while (NativeMethods.GetMessageW(out var message, IntPtr.Zero, 0, 0) > 0)
        {
            NativeMethods.TranslateMessage(ref message);
            NativeMethods.DispatchMessageW(ref message);
        }
    }

    private IntPtr WindowProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (message == 0x0312)   // WM_HOTKEY
        {
            Pressed?.Invoke();
            return IntPtr.Zero;
        }
        if (message == NativeMethods.WM_APP + 20)
        {
            var work = _pendingWork;
            if (work is not null)
            {
                try
                {
                    _pendingResult = work();
                }
                catch (Exception error)
                {
                    _pendingResult = new HotkeyRegistration(HotkeyRegistrationState.Failed, 0, error.Message);
                }
            }
            _pendingDone.Set();
            return IntPtr.Zero;
        }
        if (message == NativeMethods.WM_APP + 19)
        {
            NativeMethods.PostQuitMessage(0);
            return IntPtr.Zero;
        }
        return NativeMethods.DefWindowProcW(window, message, wParam, lParam);
    }
}
