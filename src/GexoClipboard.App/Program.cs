using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Linq;
using System.Threading;
using System.Windows.Threading;
using GexoClipboard.Core;
using GexoClipboard.Platform;
using GexoClipboard.Store;

namespace GexoClipboard.App;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // Counters only, for someone helping: no content, no file names.
        if (args.Contains("--diagnostics"))
        {
            ConsoleAttach.Attach();
            string diagnosticsStore = ArgumentValue(args, "--store") ?? StorePaths.Default.Root;
            string outPath = ArgumentValue(args, "--out")
                ?? Path.Combine(Path.GetTempPath(), "gexoclipboard-diagnostics.txt");
            using var store = new ItemStore(new StorePaths(diagnosticsStore));
            store.Initialize();
            var extra = new Dictionary<string, string>
            {
                ["app_version"] = typeof(Program).Assembly.GetName().Version?.ToString() ?? "unknown",
                ["os"] = Environment.OSVersion.VersionString,
                ["runtime"] = Environment.Version.ToString(),
                ["process_handles"] = System.Diagnostics.Process.GetCurrentProcess().HandleCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["working_set_mb"] = (System.Diagnostics.Process.GetCurrentProcess().WorkingSet64 / 1048576.0).ToString("F1", System.Globalization.CultureInfo.InvariantCulture),
            };
            DiagnosticsReport.Write(store, outPath, extra);
            Console.WriteLine($"diagnostics_written={outPath}");
            return 0;
        }

        if (args.Contains("--autostart"))
        {
            ConsoleAttach.Attach();
            string mode = ArgumentValue(args, "--autostart") ?? "status";
            bool ok;
            string message;
            switch (mode)
            {
                case "on":
                    ok = Autostart.Enable(out message);
                    break;
                case "off":
                    ok = Autostart.Disable(out message);
                    break;
                default:
                    ok = true;
                    message = Autostart.IsEnabled() ? "autostart is on" : "autostart is off";
                    break;
            }
            Console.WriteLine($"autostart_{mode}={ok} {message}");
            return ok ? 0 : 1;
        }

        if (args.Contains("--screenshot"))
        {
            ConsoleAttach.Attach();
            string shotStore = ArgumentValue(args, "--store") ?? StorePaths.Default.Root;
            string shotPath = ArgumentValue(args, "--out") ?? Path.Combine(Path.GetTempPath(), "gexoclipboard-palette.png");
            return ScreenshotRunner.Run(new StorePaths(shotStore), shotPath);
        }

        if (args.Contains("--measure"))
        {
            ConsoleAttach.Attach();
            return MeasureRunner.Run(args);
        }

        string storeRoot = ArgumentValue(args, "--store") ?? StorePaths.Default.Root;
        using var single = new Mutex(true, @"Local\GexoClipboard", out bool isFirst);
        if (!isFirst) return 0;

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var host = new AppHost(Dispatcher.CurrentDispatcher, new StorePaths(storeRoot));
        var armed = host.ArmConfiguredHotkey();
        host.StartTray();
        if (host.Settings.WarmPaletteOnStart) host.WarmPaletteOnIdle();
        host.Settings.Save(host.Paths);

        if (armed.Live is null)
        {
            MessageBox.Show(armed.Message, "GexoClipboard", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        return app.Run();
    }

    private static string? ArgumentValue(string[] args, string name)
    {
        int index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }
}

/// <summary>
/// The three numbers the shell has to prove, measured on the same code path the hotkey and
/// the palette use: hotkey press to drawn list, the hotkey arming and its conflict
/// behaviour, and focus going back to the window he came from.
/// </summary>
internal static class MeasureRunner
{
    private const int NoDesktop = 77;

    public static int Run(string[] args)
    {
        if (!ClipboardWriter.SetText("gexoclipboard measure").Ok)
        {
            Console.WriteLine("desktop=none");
            Console.WriteLine("SKIPPED: no interactive desktop, so the shell cannot be measured here.");
            return NoDesktop;
        }

        string root = ArgumentValue(args, "--store") ?? Path.Combine(Path.GetTempPath(), "gexoclipboard-measure");
        var paths = new StorePaths(root);
        int seedRows = int.TryParse(ArgumentValue(args, "--seed"), out int seedCount) ? seedCount : 200;
        int seedWritten;
        try
        {
            seedWritten = Seed(paths, seedRows);
        }
        catch (Exception error)
        {
            Console.WriteLine($"seed_exception={error.GetType().Name}: {error.Message}");
            Console.WriteLine(error.StackTrace);
            return 1;
        }

        // A number measured against a store that did not take the rows it was told to take
        // is not a number. Say how many landed, and refuse to measure if it is short.
        Console.WriteLine($"seed_rows_requested={seedRows} seed_rows_written={seedWritten}");
        if (seedWritten != seedRows)
        {
            Console.WriteLine("seed_rows_mismatch: the store did not take every row, so nothing here is measured");
            return 1;
        }

        bool warm = args.Contains("--warm");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        int result = 0;
        app.Startup += (_, _) =>
        {
            try
            {
                result = Measure(app.Dispatcher, paths, warm);
            }
            catch (Exception error)
            {
                Console.WriteLine($"measure_exception={error.GetType().Name}: {error.Message}");
                Console.WriteLine(error.StackTrace);
                result = 1;
            }
            app.Shutdown();
        };
        app.Run();
        return result;
    }

    private static int Measure(Dispatcher dispatcher, StorePaths paths, bool warm)
    {
        using var host = new AppHost(dispatcher, paths, startCapture: false);
        int failures = 0;
        Console.WriteLine($"stored_rows={host.Store.Count()}");

        // 1. The hotkey arms at the default, on this machine.
        host.Settings.Hotkey = HotkeyBinding.Default.Describe();
        var armed = host.ArmConfiguredHotkey();
        Console.WriteLine($"hotkey_armed={(armed.Live?.Describe() ?? "none")}");
        Console.WriteLine($"hotkey_arm_message={armed.Message}");
        if (armed.Live is null) failures++;

        // 2. A conflict: another program holds Ctrl+Alt+V, so arming it must name it and
        //    keep a working binding instead of going quiet.
        using (var other = new Win32HotkeyRegistrar())
        {
            HotkeyBinding.TryParse("Ctrl+Alt+V", out var contested, out _);
            var held = other.TryRegister(contested);
            Console.WriteLine($"conflict_holder_registered={held.Ok} conflict_holder_message={held.Message}");

            host.Settings.Hotkey = contested.Describe();
            var conflicted = host.ArmConfiguredHotkey();
            Console.WriteLine($"hotkey_conflict_taken={conflicted.RequestedTaken}");
            Console.WriteLine($"hotkey_conflict_live={conflicted.Live?.Describe() ?? "none"}");
            Console.WriteLine($"hotkey_conflict_message={conflicted.Message}");
            if (!conflicted.RequestedTaken || conflicted.Live is null) failures++;
        }

        Console.WriteLine("stage=conflict-done");
        // Put the default back for the timing runs.
        host.Settings.Hotkey = HotkeyBinding.Default.Describe();
        host.ArmConfiguredHotkey();

        Console.WriteLine($"stage=default-rearmed live={host.Hotkeys.Live?.Describe() ?? "none"}");
        if (warm)
        {
            double warmup = host.WarmPalette();
            Console.WriteLine($"palette_warmup_ms={warmup:F1}");
        }

        // 3. Hotkey press to drawn list, through the real message and the real window.
        var pressToDrawn = new List<double>();
        for (int i = 0; i < 5; i++)
        {
            var stopwatch = Stopwatch.StartNew();
            host.SimulateHotkeyPress();
            bool drawn = WaitUntil(dispatcher, () => host.Palette is { IsVisible: true }, 3000);
            if (!drawn)
            {
                Console.WriteLine("hotkey_press: the palette never appeared");
                failures++;
                break;
            }
            dispatcher.Invoke(() => { }, DispatcherPriority.Render);
            stopwatch.Stop();
            pressToDrawn.Add(stopwatch.Elapsed.TotalMilliseconds);
            Console.WriteLine($"hotkey_press_sample_ms: {stopwatch.Elapsed.TotalMilliseconds:F1}");
            host.ClosePalette(restoreFocus: false);
        }

        // 4. The same, measured from the call that opens the palette.
        var openToDrawn = new List<double>();
        for (int i = 0; i < 5; i++)
        {
            double openMs = host.OpenPaletteAndMeasure();
            openToDrawn.Add(openMs);
            Console.WriteLine($"open_call_sample_ms: {openMs:F1}");
            host.ClosePalette(restoreFocus: false);
        }

        // 5. Focus comes back to the window he came from.
        var target = new Window
        {
            Title = "GexoClipboard focus target",
            Width = 300,
            Height = 200,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Background = System.Windows.Media.Brushes.DarkSlateBlue,
        };
        target.Show();
        target.Activate();
        dispatcher.Invoke(() => { }, DispatcherPriority.Render);
        IntPtr targetHandle = new System.Windows.Interop.WindowInteropHelper(target).Handle;
        bool targetHadFocus = FocusMemory.Foreground() == targetHandle;

        host.OpenPalette();
        dispatcher.Invoke(() => { }, DispatcherPriority.Render);
        IntPtr paletteFocus = FocusMemory.Foreground();
        host.Palette?.Pick();
        dispatcher.Invoke(() => { }, DispatcherPriority.Render);
        bool focusReturned = FocusMemory.Foreground() == targetHandle;
        Console.WriteLine($"focus_target_had_focus={targetHadFocus}");
        Console.WriteLine($"focus_palette_had_focus={paletteFocus != targetHandle}");
        Console.WriteLine($"focus_returned={focusReturned}");
        if (targetHadFocus && !focusReturned) failures++;

        target.Close();

        Console.WriteLine(FormattableString.Invariant(
            $"hotkey_press_to_drawn_ms: median={Median(pressToDrawn):F1} p95={P95(pressToDrawn):F1} n={pressToDrawn.Count}"));
        Console.WriteLine(FormattableString.Invariant(
            $"open_call_to_drawn_ms: median={Median(openToDrawn):F1} p95={P95(openToDrawn):F1} n={openToDrawn.Count}"));
        Console.WriteLine($"failures={failures}");
        return failures == 0 ? 0 : 1;
    }

    private static bool WaitUntil(Dispatcher dispatcher, Func<bool> condition, int timeoutMs)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.ElapsedMilliseconds < timeoutMs)
        {
            if (dispatcher.Invoke(condition)) return true;
            dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Thread.Sleep(5);
        }
        return dispatcher.Invoke(condition);
    }

    private static int Seed(StorePaths paths, int count)
    {
        using var store = new ItemStore(paths);
        store.Initialize();
        long before = store.Count();
        var service = new CaptureService(store, Array.Empty<string>());
        for (int i = 0; i < count; i++)
        {
            var item = new GexoClipboard.Core.CapturedItem
            {
                Kind = GexoClipboard.Core.ItemKind.Text,
                Body = $"seed entry {i} the quick brown fox jumps over the lazy dog",
                Preview = $"seed entry {i} the quick brown fox jumps over the lazy dog",
                SourceExe = "seed.exe",
            };
            GexoClipboard.Core.ItemCaps.Apply(item);
            service.Accept(new ClipboardFacts { SourceExe = "seed.exe" }, () => item);
        }

        return (int)(store.Count() - before);
    }

    private static double Median(List<double> values)
    {
        if (values.Count == 0) return 0;
        var sorted = values.OrderBy(v => v).ToList();
        return sorted[sorted.Count / 2];
    }

    private static double P95(List<double> values)
    {
        if (values.Count == 0) return 0;
        var sorted = values.OrderBy(v => v).ToList();
        return sorted[Math.Clamp((int)Math.Ceiling(sorted.Count * 0.95) - 1, 0, sorted.Count - 1)];
    }

    private static string? ArgumentValue(string[] args, string name)
    {
        int index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }
}
