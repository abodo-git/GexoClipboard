using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Threading;
using GexoClipboard.Core;
using GexoClipboard.Platform;
using GexoClipboard.Store;

namespace GexoClipboard.App;

/// <summary>
/// Wires the pieces together: the store, the capture worker, the hotkey, the tray and the
/// palette. Everything the palette does to the outside world goes through here, so the
/// measurement harness drives exactly the same code the hotkey does.
/// </summary>
public sealed class AppHost : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly ItemStore _store;
    private readonly CaptureService _service;
    private readonly ClipboardCapture _capture;
    private readonly HotkeyService _hotkeys;
    private readonly Win32HotkeyRegistrar? _registrar;
    private readonly FocusMemory _focus = new();
    private readonly object _gate = new();

    private PaletteWindow? _palette;
    private PaletteViewModel? _model;
    private TrayIcon? _tray;
    private bool _paused;
    private bool _disposed;

    public AppHost(Dispatcher dispatcher, StorePaths paths, HotkeyBinding? binding = null, bool startCapture = true)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        Paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _store = new ItemStore(paths);
        _store.Initialize();
        StartupSweep = _store.SweepOrphansAtStartup();

        Settings = AppSettings.Load(paths);
        if (binding is not null) Settings.Hotkey = binding.Describe();

        _service = new CaptureService(_store, Settings.IgnoreList);
        _capture = new ClipboardCapture(_store, _service);
        if (startCapture) _capture.Start(out _);

        _registrar = new Win32HotkeyRegistrar();
        _registrar.Pressed += () => _dispatcher.BeginInvoke(OpenPalette);
        _hotkeys = new HotkeyService(_registrar, new[] { HotkeyBinding.Default });
    }

    public StorePaths Paths { get; }

    public AppSettings Settings { get; }

    public ItemStore Store => _store;

    /// <summary>What the startup sweep did. Skipped means an empty database with pictures on disk.</summary>
    public OrphanSweepResult? StartupSweep { get; private set; }

    public HotkeyService Hotkeys => _hotkeys;

    public FocusMemory Focus => _focus;

    public ClipboardCapture Capture => _capture;

    public bool Paused => _paused;

    public PaletteWindow? Palette => _palette;

    public HotkeyArmResult ArmConfiguredHotkey()
    {
        HotkeyBinding binding = HotkeyBinding.Default;
        if (HotkeyBinding.TryParse(Settings.Hotkey, out var parsed, out _)) binding = parsed;
        return _hotkeys.Arm(binding);
    }

    public void StartTray()
    {
        _tray = new TrayIcon(
            open: OpenPalette,
            settings: OpenSettings,
            togglePause: TogglePause,
            quit: () => System.Windows.Application.Current.Shutdown());
        _tray.Show(Settings.Hotkey, _paused);
    }

    public void TogglePause()
    {
        _paused = !_paused;
        if (_paused)
        {
            _capture.Stop();
        }
        else
        {
            _capture.Start(out _);
        }
        _tray?.Update(Settings.Hotkey, _paused);
    }

    public void OpenPalette()
    {
        lock (_gate)
        {
            if (_palette is { IsVisible: true })
            {
                _palette.FocusSearch();
                return;
            }

            _focus.Remember();
            _model = new PaletteViewModel(_store);
            _model.Refresh();
            _palette = new PaletteWindow(_model, OnPicked);
            _palette.DeleteRequested += (_, _) => DeleteSelected();
            _palette.Closed += (_, _) =>
            {
                _model?.Dispose();
                _model = null;
                _palette = null;
            };
            _palette.ShowNearCursor();
        }
    }

    /// <summary>
    /// Pays for creating a window and laying the palette out before the first press, so the
    /// press he feels in the morning is not the one carrying WPF's cold start. Returns what it
    /// cost at startup, which is the honest other side of the trade.
    /// </summary>
    public double WarmPalette()
    {
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var model = new PaletteViewModel(_store);
        model.Refresh();
        var window = new PaletteWindow(model, _ => { })
        {
            ShowInTaskbar = false,
            ShowActivated = false,
            Opacity = 0,
            WindowStyle = System.Windows.WindowStyle.None,
            Left = -32000,
            Top = -32000,
        };
        var helper = new System.Windows.Interop.WindowInteropHelper(window);
        helper.EnsureHandle();
        window.WarmLayout();
        window.Close();
        model.Dispose();
        stopwatch.Stop();
        return stopwatch.Elapsed.TotalMilliseconds;
    }

    /// <summary>
    /// Warms the palette once the app is idle, so login is not held up by it. Never shown and
    /// never activated: the window is created off screen at zero opacity and closed again.
    /// </summary>
    public void WarmPaletteOnIdle()
    {
        _dispatcher.BeginInvoke(
            new Action(() =>
            {
                try
                {
                    WarmPalette();
                }
                catch (Exception)
                {
                    // A warm-up that fails is not worth a crash at login; the first press will
                    // simply be slower, which is what happened before this existed.
                }
            }),
            System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    /// <summary>Opens the palette and returns the milliseconds until it is drawn.</summary>
    public double OpenPaletteAndMeasure()
    {
        lock (_gate)
        {
            _focus.Remember();
            _model = new PaletteViewModel(_store);
            _model.Refresh();
            _palette = new PaletteWindow(_model, OnPicked);
            _palette.Closed += (_, _) =>
            {
                _model?.Dispose();
                _model = null;
                _palette = null;
            };
            return _palette.ShowAndMeasure();
        }
    }

    public void ClosePalette(bool restoreFocus)
    {
        PaletteWindow? palette = _palette;
        _palette = null;
        palette?.Hide();
        if (restoreFocus) _focus.Restore();
    }

    /// <summary>Puts the chosen row back on the clipboard, then hands focus back.</summary>
    public bool CopyToClipboard(ItemRecord row)
    {
        ClipboardWriteResult result = row.Kind switch
        {
            ItemKind.Image when !string.IsNullOrEmpty(row.ImagePath) =>
                ClipboardWriter.SetImage(File.ReadAllBytes(_store.Images.FullPath(row.ImagePath))),
            ItemKind.Html when !string.IsNullOrEmpty(row.RawHtml) => ClipboardWriter.SetHtml(row.RawHtml, null),
            ItemKind.Files when row.Files.Count > 0 => ClipboardWriter.SetFiles(row.Files),
            _ => ClipboardWriter.SetText(row.Body ?? string.Empty),
        };

        if (result.Ok)
        {
            _capture.NoteOwnWrite(result.SequenceNumber);
            _store.MarkUsed(row.Id, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        }
        return result.Ok;
    }

    public void DeleteSelected()
    {
        if (_palette?.Model.Selected is { } row)
        {
            _store.Delete(row.Id);
            _palette.Model.Refresh();
        }
    }

    /// <summary>Measurement only: the message the OS posts when the hotkey is pressed.</summary>
    public void SimulateHotkeyPress() => _registrar?.SimulatePress();

    public void OpenSettings()
    {
        var window = new SettingsWindow(this);
        window.ShowDialog();
    }

    private void OnPicked(ItemRecord? row)
    {
        bool restore = true;
        if (row is not null) CopyToClipboard(row);
        ClosePalette(restore);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _tray?.Dispose();
        _capture.Dispose();
        _registrar?.Dispose();
        _store.Dispose();
    }
}
