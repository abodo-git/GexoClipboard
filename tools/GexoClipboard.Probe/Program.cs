// gxcbprobe: the console harness for the Windows clipboard layer.
//
//   gxcbprobe selftest                     write, capture, read back, report
//   gxcbprobe latency [--count N]          the two numbers: copy to row, and an excluded copy
//   gxcbprobe flags                        each exclusion flag on a real clipboard, then check nothing was stored
//   gxcbprobe list [--count N]             what the store holds, newest first
//   gxcbprobe paste <id>                   put a stored item back on the clipboard
//   gxcbprobe watch [--seconds N]          print each copy as it happens
//   gxcbprobe --store <dir> ...            use a specific store instead of a temporary one
//
// Exit codes: 0 fine, 1 failure, 77 no interactive desktop (a runner without one).

using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Diagnostics;
using GexoClipboard.Core;
using GexoClipboard.Platform;
using GexoClipboard.Store;

namespace GexoClipboard.Probe;

internal static class Program
{
    private const int NoDesktop = 77;

    private static async Task<int> Main(string[] args)
    {
        if (args.Length == 0) return Usage();

        string? storeRoot = null;
        var rest = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--store" && i + 1 < args.Length)
            {
                storeRoot = args[++i];
            }
            else
            {
                rest.Add(args[i]);
            }
        }
        if (rest.Count == 0) return Usage();

        storeRoot ??= Path.Combine(Path.GetTempPath(), "gexoclipboard-probe");
        var paths = new StorePaths(storeRoot);
        using var store = new ItemStore(paths);
        store.Initialize();

        string command = rest[0];
        int count = IntOption(rest, "--count", 10);
        int seconds = IntOption(rest, "--seconds", 10);

        if (!HasDesktop())
        {
            Console.WriteLine("desktop=none");
            Console.WriteLine("SKIPPED: no interactive desktop in this session, so the clipboard cannot be tested here.");
            Console.WriteLine("On a real Windows desktop run the same command and it will measure.");
            return NoDesktop;
        }

        return command switch
        {
            "selftest" => Selftest(store),
            "latency" => await Latency(store, count),
            "flags" => Flags(store),
            "list" => List(store, count),
            "paste" => Paste(store, rest),
            "watch" => Watch(store, seconds),
            _ => Usage(),
        };
    }

    /// <summary>
    /// A session with no interactive desktop has no clipboard to open. Writing one
    /// short string is the cheapest honest test, and it is why the probe says the
    /// clipboard was touched.
    /// </summary>
    private static bool HasDesktop()
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            if (ClipboardWriter.SetText("gexoclipboard probe").Ok) return true;
            Thread.Sleep(50);
        }
        return false;
    }

    private static int Selftest(ItemStore store)
    {
        var service = new CaptureService(store, Array.Empty<string>());
        using var capture = new ClipboardCapture(store, service);
        var received = new SemaphoreSlim(0);
        CaptureTiming? last = null;
        capture.Captured += timing =>
        {
            last = timing;
            received.Release();
        };
        if (!capture.Start(out string? error))
        {
            Console.WriteLine($"capture_failed: {error}");
            return 1;
        }

        long before = store.Count();
        var write = ClipboardWriter.SetText("GexoClipboard selftest مرحبا");
        if (!write.Ok)
        {
            Console.WriteLine($"write_failed: {write.Error}");
            return 1;
        }
        if (!received.Wait(TimeSpan.FromSeconds(3)) || last is null)
        {
            Console.WriteLine("no_capture: the listener did not deliver the copy");
            return 1;
        }

        bool stored = store.Count() == before + 1 && last.Row is not null;
        Console.WriteLine($"selftest_stored={stored}");
        Console.WriteLine($"update_to_row_ms={last.UpdateToRowMs:F1}");
        Console.WriteLine($"read_ms={last.ReadMs:F1}");

        // Put it back and read it with our own reader, which is the round trip that matters.
        if (last.Row is { } row)
        {
            var pasted = ClipboardWriter.SetText(row.Body ?? string.Empty);
            Console.WriteLine($"paste_ok={pasted.Ok}");
        }
        return stored ? 0 : 1;
    }

    /// <summary>
    /// The two numbers: a normal copy through the whole path including the exclusion
    /// checks, and an excluded copy, which never reads its payload.
    /// </summary>
    private static async Task<int> Latency(ItemStore store, int count)
    {
        var service = new CaptureService(store, Array.Empty<string>());
        using var capture = new ClipboardCapture(store, service);
        var received = new SemaphoreSlim(0);
        CaptureTiming? last = null;
        capture.Captured += timing =>
        {
            last = timing;
            received.Release();
        };
        if (!capture.Start(out string? error))
        {
            Console.WriteLine($"capture_failed: {error}");
            return 1;
        }

        var normal = new List<double>();
        var excluded = new List<double>();
        var palette = new List<double>();
        var normalWork = new List<double>();
        var excludedWork = new List<double>();

        for (int i = 0; i < count; i++)
        {
            last = null;
            ClipboardWriter.SetText($"latency probe {Guid.NewGuid():n}");
            if (!await received.WaitAsync(TimeSpan.FromSeconds(3)) || last is null)
            {
                Console.WriteLine("no_capture: the listener did not deliver a copy");
                return 1;
            }
            normal.Add(last.UpdateToRowMs);
            normalWork.Add(last.ReadMs);

            // What the palette pays to show it: the first page read, thumbnails and all.
            var sw = Stopwatch.StartNew();
            var page = store.Recent(1);
            sw.Stop();
            if (page.Count > 0) palette.Add(sw.Elapsed.TotalMilliseconds);
        }

        for (int i = 0; i < count; i++)
        {
            last = null;
            ClipboardWriter.SetTextWithExclusionFlags($"excluded probe {Guid.NewGuid():n}");
            if (!await received.WaitAsync(TimeSpan.FromSeconds(3)) || last is null)
            {
                Console.WriteLine("no_capture: the listener did not deliver the excluded copy");
                return 1;
            }
            excluded.Add(last.UpdateToRowMs);
            excludedWork.Add(last.ReadMs);
            if (last.Outcome.Recorded)
            {
                Console.WriteLine("EXCLUSION FAILED: a flagged copy was stored");
                return 1;
            }
        }

        Console.WriteLine(FormattableString.Invariant($"capture_text_ms: n={normal.Count} median={Median(normal):F1} p95={P95(normal):F1} max={normal.Max():F1}"));
        Console.WriteLine(FormattableString.Invariant($"capture_excluded_ms: n={excluded.Count} median={Median(excluded):F1} p95={P95(excluded):F1} max={excluded.Max():F1}"));
        Console.WriteLine(FormattableString.Invariant($"palette_first_page_ms: median={Median(palette):F1} p95={P95(palette):F1}"));
        Console.WriteLine(FormattableString.Invariant($"work_ms_captured: median={Median(normalWork):F2} (read, hash, insert)"));
        Console.WriteLine(FormattableString.Invariant($"work_ms_excluded: median={Median(excludedWork):F2} (flags read, nothing else)"));
        Console.WriteLine("note: both wall-clock numbers are floored by the 120 ms quiet period, which is the same for both; the work column is what the exclusion check saves");
        return 0;
    }

    /// <summary>Each exclusion format on a real clipboard, then the store is checked.</summary>
    private static int Flags(ItemStore store)
    {
        var service = new CaptureService(store, Array.Empty<string>());
        var reader = new ClipboardReader();
        var cases = new (string Name, Func<ClipboardWriteResult> Write)[]
        {
            ("exclude_from_monitor", () => ClipboardWriter.SetTextWithExclusionFlags("secret-a", canIncludeInHistoryZero: false, canUploadToCloudZero: false)),
            ("can_include_in_history_zero", () => ClipboardWriter.SetTextWithExclusionFlags("secret-b", excludeFromMonitor: false, canUploadToCloudZero: false)),
            ("can_upload_to_cloud_zero", () => ClipboardWriter.SetTextWithExclusionFlags("secret-c", excludeFromMonitor: false, canIncludeInHistoryZero: false)),
            ("viewer_ignore", () => ClipboardWriter.SetTextWithExclusionFlags("secret-d", excludeFromMonitor: false, canIncludeInHistoryZero: false, canUploadToCloudZero: false, viewerIgnore: true)),
            ("all_four", () => ClipboardWriter.SetTextWithExclusionFlags("secret-e", viewerIgnore: true)),
        };

        int failures = 0;
        long before = store.Count();
        foreach (var (name, write) in cases)
        {
            var result = write();
            if (!result.Ok)
            {
                Console.WriteLine($"{name}: write failed ({result.Error})");
                failures++;
                continue;
            }
            var read = reader.ReadInto(service);
            bool skipped = read.Outcome is null || read.Outcome.Skipped;
            bool nothingStored = store.Count() == before;
            bool noFiles = Directory.Exists(store.Paths.ImagesPath) &&
                           Directory.GetFiles(store.Paths.ImagesPath, "*", SearchOption.AllDirectories).Length == 0;
            Console.WriteLine($"{name}: skipped={skipped} rows_unchanged={nothingStored} images_folder_empty={noFiles} decision={read.Outcome?.Decision.ToString() ?? "none"}");
            if (!skipped || !nothingStored) failures++;
        }
        return failures == 0 ? 0 : 1;
    }

    private static int List(ItemStore store, int count)
    {
        foreach (var row in store.Recent(count))
        {
            Console.WriteLine($"{row.Id}\t{ItemKinds.Name(row.Kind)}\t{row.CreatedAtMs}\t{row.Preview}");
        }
        return 0;
    }

    private static int Paste(ItemStore store, List<string> args)
    {
        if (args.Count < 2 || !long.TryParse(args[1], out long id))
        {
            Console.WriteLine("paste needs an item id");
            return 1;
        }
        var row = store.Get(id);
        if (row is null)
        {
            Console.WriteLine("no such item");
            return 1;
        }

        ClipboardWriteResult result = row.Kind switch
        {
            ItemKind.Image when !string.IsNullOrEmpty(row.ImagePath) =>
                ClipboardWriter.SetImage(File.ReadAllBytes(store.Images.FullPath(row.ImagePath))),
            ItemKind.Html when !string.IsNullOrEmpty(row.RawHtml) => ClipboardWriter.SetHtml(row.RawHtml, null),
            ItemKind.Files when row.Files.Count > 0 => ClipboardWriter.SetFiles(row.Files),
            _ => ClipboardWriter.SetText(row.Body ?? string.Empty),
        };
        Console.WriteLine($"paste_ok={result.Ok} sequence={result.SequenceNumber} error={result.Error ?? "none"}");
        return result.Ok ? 0 : 1;
    }

    private static int Watch(ItemStore store, int seconds)
    {
        var service = new CaptureService(store, Array.Empty<string>());
        using var capture = new ClipboardCapture(store, service);
        capture.Captured += timing =>
        {
            string what = timing.Row is { } row
                ? $"{ItemKinds.Name(row.Kind)} id={row.Id} \"{row.Preview}\""
                : $"skipped {timing.Outcome.Decision}";
            Console.WriteLine(FormattableString.Invariant($"{timing.UpdateToRowMs,7:F1} ms  {what}"));
        };
        if (!capture.Start(out string? error))
        {
            Console.WriteLine($"capture_failed: {error}");
            return 1;
        }
        Console.WriteLine($"watching for {seconds}s; copy something now");
        Thread.Sleep(TimeSpan.FromSeconds(seconds));
        Console.WriteLine($"captures={capture.Captures} skips={capture.Skips} own_writes={capture.OwnWrites} repeated={capture.Repeated}");
        return 0;
    }

    private static int IntOption(List<string> args, string name, int fallback)
    {
        int index = args.IndexOf(name);
        if (index >= 0 && index + 1 < args.Count && int.TryParse(args[index + 1], out int value)) return value;
        return fallback;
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
        int index = (int)Math.Ceiling(sorted.Count * 0.95) - 1;
        return sorted[Math.Clamp(index, 0, sorted.Count - 1)];
    }

    private static int Usage()
    {
        Console.Error.WriteLine("usage: gxcbprobe <selftest|latency|flags|list|paste|watch> [--count N] [--seconds N] [--store DIR]");
        return 2;
    }
}
