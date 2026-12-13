// gxcbprobe: the console harness for the Windows clipboard layer.
//
//   gxcbprobe selftest                     write, capture, read back, report
//   gxcbprobe latency [--count N]          the two numbers: copy to row, and an excluded copy
//   gxcbprobe flags                        each exclusion flag on a real clipboard, then check nothing was stored
//   gxcbprobe security [--allow-wipe]      the M5 audit; it clears the store at the end, so give it a throwaway one
//   gxcbprobe diagnostics [--out FILE]     counters only, nothing he copied
//   gxcbprobe soak [--minutes N]           copies for a while, then handles, memory, integrity, orphans
//   gxcbprobe device [--out FILE]          the device checks, one at a time, recorded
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
            "security" => Security(store, rest),
            "diagnostics" => Diagnostics(store, rest),
            "soak" => Soak(store, IntOption(rest, "--minutes", 5), OptionValue(rest, "--report")),
            "device" => DeviceChecks.Run(store, OptionValue(rest, "--out"), !Console.IsInputRedirected),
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


    /// <summary>
    /// The M5 audit. Every case runs against the real store and the real images folder, and
    /// the last one searches everything the product wrote for the secret it was given. One
    /// line per case, exit 1 if any of them failed.
    /// </summary>
    private static int Security(ItemStore store, List<string> args)
    {
        int failures = 0;

        // The audit ends by clearing the store. That is the point of it, and it is exactly why
        // it must never run against the history he has built up: pointed at his real store, it
        // would delete months of it to prove a flag works.
        long existing = store.Count();
        if (existing > 0 && !args.Contains("--allow-wipe"))
        {
            Console.WriteLine($"refusing to run: this store holds {existing:N0} entries and the audit clears it at the end.");
            Console.WriteLine(@"Run it against a throwaway store instead:  gxcbprobe security --store %TEMP%\gexo-audit");
            Console.WriteLine("If you really mean to destroy this store, add --allow-wipe.");
            return 1;
        }

        void Check(string name, bool ok, string detail)
        {
            Console.WriteLine($"{name}: {(ok ? "PASS" : "FAIL")} {detail}");
            if (!ok) failures++;
        }

        string imagesRoot = store.Paths.ImagesPath;
        int ImageFileCount() => Directory.Exists(imagesRoot)
            ? Directory.GetFiles(imagesRoot, "*", SearchOption.AllDirectories).Length
            : 0;

        const string Secret = "SECRET-MARK-7F3A";
        var reader = new ClipboardReader();
        var service = new CaptureService(store, Array.Empty<string>());
        string ownExe = Path.GetFileName(Environment.ProcessPath) ?? "gxcbprobe.exe";

        // 1. Every exclusion format on real text, through the production reader.
        var flagCases = new (string Name, Func<ClipboardWriteResult> Write)[]
        {
            ("text_exclude_from_monitor", () => ClipboardWriter.SetTextWithExclusionFlags(Secret + "-a", canIncludeInHistoryZero: false, canUploadToCloudZero: false)),
            ("text_can_include_zero", () => ClipboardWriter.SetTextWithExclusionFlags(Secret + "-b", excludeFromMonitor: false, canUploadToCloudZero: false)),
            ("text_can_upload_zero", () => ClipboardWriter.SetTextWithExclusionFlags(Secret + "-c", excludeFromMonitor: false, canIncludeInHistoryZero: false)),
            ("text_viewer_ignore", () => ClipboardWriter.SetTextWithExclusionFlags(Secret + "-d", excludeFromMonitor: false, canIncludeInHistoryZero: false, canUploadToCloudZero: false, viewerIgnore: true)),
            ("text_all_four", () => ClipboardWriter.SetTextWithExclusionFlags(Secret + "-e", viewerIgnore: true)),
        };
        foreach (var (name, write) in flagCases)
        {
            long rowsBefore = store.Count();
            int filesBefore = ImageFileCount();
            var wrote = write();
            if (!wrote.Ok)
            {
                Check(name, false, $"the clipboard refused the write ({wrote.Error})");
                continue;
            }
            Thread.Sleep(150);
            var read = reader.ReadInto(service);
            bool skipped = read.Outcome is null || read.Outcome.Skipped;
            bool rowsSame = store.Count() == rowsBefore;
            bool filesSame = ImageFileCount() == filesBefore;
            Check(name, skipped && rowsSame && filesSame,
                $"skipped={skipped} rows_unchanged={rowsSame} no_new_image_files={filesSame} decision={read.Outcome?.Decision.ToString() ?? "none"}");
        }

        // 2. The same on a picture: an excluded screenshot leaves no row, no file, no temp file.
        long imageRowsBefore = store.Count();
        int imageFilesBefore = ImageFileCount();
        var imageWrite = ClipboardWriter.SetImageWithExclusionFlags(TinyPng(0x20, 0x80, 0xE0));
        if (!imageWrite.Ok)
        {
            Check("image_all_four", false, $"the clipboard refused the write ({imageWrite.Error})");
        }
        else
        {
            Thread.Sleep(150);
            var read = reader.ReadInto(service);
            bool skipped = read.Outcome is null || read.Outcome.Skipped;
            bool rowsSame = store.Count() == imageRowsBefore;
            bool filesSame = ImageFileCount() == imageFilesBefore;
            Check("image_all_four", skipped && rowsSame && filesSame,
                $"skipped={skipped} rows_unchanged={rowsSame} no_new_image_files={filesSame} decision={read.Outcome?.Decision.ToString() ?? "none"}");
        }

        // 3. The ignore list, end to end, for every kind of payload. The probe ignores itself,
        //    which is what an ignored program's copy looks like to the capture path.
        var owner = ProcessNames.OwnerOfClipboard();
        Console.WriteLine($"clipboard_owner_exe={owner.Exe} ignore_entry={ownExe}");
        var ignoring = new CaptureService(store, new[] { ownExe });
        var ignoreCases = new (string Name, Func<ClipboardWriteResult> Write)[]
        {
            ("ignore_text", () => ClipboardWriter.SetText(Secret + "-ignored-text")),
            ("ignore_files", () => ClipboardWriter.SetFiles(new[] { Path.Combine(Path.GetTempPath(), Secret + "-ignored.txt") })),
            ("ignore_html", () => ClipboardWriter.SetHtml("<b>" + Secret + "-ignored-html</b>", null)),
            ("ignore_image", () => ClipboardWriter.SetImage(TinyPng(0xE0, 0x30, 0x30))),
        };
        foreach (var (name, write) in ignoreCases)
        {
            long rowsBefore = store.Count();
            int filesBefore = ImageFileCount();
            var wrote = write();
            if (!wrote.Ok)
            {
                Check(name, false, $"the clipboard refused the write ({wrote.Error})");
                continue;
            }
            Thread.Sleep(150);
            var read = reader.ReadInto(ignoring);
            bool skipped = read.Outcome is null || read.Outcome.Skipped;
            bool rowsSame = store.Count() == rowsBefore;
            bool filesSame = ImageFileCount() == filesBefore;
            Check(name, skipped && rowsSame && filesSame,
                $"skipped={skipped} rows_unchanged={rowsSame} no_new_image_files={filesSame} decision={read.Outcome?.Decision.ToString() ?? "none"}");
        }

        // 4. Pause: nothing is taken while it is off, and capture comes back when it is on.
        using (var capture = new ClipboardCapture(store, new CaptureService(store, Array.Empty<string>())))
        {
            if (!capture.Start(out string? startError))
            {
                Check("pause", false, $"the listener could not start ({startError})");
            }
            else
            {
                ClipboardWriter.SetText(Secret + "-while-running");
                bool tookRunning = WaitForRow(store, Secret + "-while-running", 4000);
                capture.Stop();
                Thread.Sleep(250);
                long rowsWhenStopped = store.Count();
                ClipboardWriter.SetText(Secret + "-while-paused");
                Thread.Sleep(900);
                bool tookPaused = store.Count() > rowsWhenStopped;
                bool resumed = capture.Start(out _);
                ClipboardWriter.SetText(Secret + "-after-resume");
                bool tookResumed = resumed && WaitForRow(store, Secret + "-after-resume", 4000);
                Check("pause", tookRunning && !tookPaused && tookResumed,
                    $"captured_while_running={tookRunning} captured_while_paused={tookPaused} captured_after_resume={tookResumed}");
            }
        }

        try
        {
        // 5. Clear history: the rows, the files, the space, and the secret in the database.
        service.Accept(new ClipboardFacts { SourceExe = ownExe }, () => new CapturedItem
        {
            Kind = ItemKind.Text,
            Body = Secret + "-clear-text",
            Preview = Secret + "-clear-text",
            SourceExe = ownExe,
        });
        var picture = ImageItem(0x10, 0xC0, 0x10);
        service.Accept(new ClipboardFacts { SourceExe = ownExe }, () => picture);
        // A real store is bigger than a page, so give the vacuum something to reclaim and
        // give the search something to find if the pages survive the delete.
        string filler = new string('f', 2000);
        for (int i = 0; i < 300; i++)
        {
            string body = Secret + "-bulk-" + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + "-" + filler;
            service.Accept(new ClipboardFacts { SourceExe = ownExe }, () => new CapturedItem
            {
                Kind = ItemKind.Text,
                Body = body,
                Preview = body[..120],
                SourceExe = ownExe,
            });
        }
        long rowsBeforeClear = store.Count();
        long dbBefore = store.Paths.DatabaseBytes;
        int filesBeforeClear = ImageFileCount();
        int cleared = store.ClearAll();
        store.SweepOrphans();
        store.Vacuum();
        long dbAfter = store.Paths.DatabaseBytes;
        bool secretInDatabase = FileHasText(store.Paths.DatabasePath, Secret);
        int tempLeft = Directory.Exists(imagesRoot)
            ? Directory.GetFiles(imagesRoot, "*.tmp*", SearchOption.AllDirectories).Length
            : 0;
        Check("clear_history",
            rowsBeforeClear >= 2 && store.Count() == 0 && ImageFileCount() == 0 && dbAfter < dbBefore && !secretInDatabase && tempLeft == 0,
            $"rows_before={rowsBeforeClear} cleared={cleared} rows_after={store.Count()} image_files_before={filesBeforeClear} image_files_after={ImageFileCount()} db_before={dbBefore} db_after={dbAfter} secret_in_database={secretInDatabase} temp_files_left={tempLeft}");

        // 6. Deleting one picture takes its file and leaves the other one alone.
        var first = InsertPicture(store, service, ownExe, 0x30, 0x30, 0xF0);
        var second = InsertPicture(store, service, ownExe, 0xF0, 0x30, 0x30);
        if (first is null || second is null)
        {
            Check("delete_one_image", false, "the two test pictures could not be stored");
        }
        else
        {
            string firstFile = store.Images.FullPath(first.ImagePath!);
            string secondFile = store.Images.FullPath(second.ImagePath!);
            bool bothThere = File.Exists(firstFile) && File.Exists(secondFile);
            bool deleted = store.Delete(first.Id);
            Check("delete_one_image",
                bothThere && deleted && !File.Exists(firstFile) && File.Exists(secondFile) && store.Get(first.Id) is null,
                $"both_files_before={bothThere} row_deleted={deleted} deleted_file_gone={!File.Exists(firstFile)} other_file_kept={File.Exists(secondFile)}");
        }

        // 7. Nothing the product wrote holds the secret: not the database, not a picture, not a log.
        var holders = new List<string>();
        foreach (string file in Directory.GetFiles(store.Paths.Root, "*", SearchOption.AllDirectories))
        {
            if (file.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) continue;
            if (FileHasText(file, Secret)) holders.Add(Path.GetFileName(file));
        }
        string reportPath = Path.Combine(store.Paths.Root, "diagnostics.txt");
        DiagnosticsReport.Write(store, reportPath);
        bool secretInReport = FileHasText(reportPath, Secret);
        Check("diagnostics_has_no_content", !secretInReport,
            $"diagnostics_written={File.Exists(reportPath)} secret_in_report={secretInReport}");

        Check("no_secret_on_disk", holders.Count == 0,
            holders.Count == 0 ? "no file under the store root holds the secret text" : "files holding it: " + string.Join(", ", holders));
        }
        catch (Exception error)
        {
            Check("clear_delete_and_scan", false, $"threw {error.GetType().Name}: {error.Message}");
        }

        Console.WriteLine($"failures={failures}");
        return failures == 0 ? 0 : 1;
    }


    /// <summary>Counters only, and it says so by never touching the content columns.</summary>
    private static int Diagnostics(ItemStore store, List<string> args)
    {
        var extra = new Dictionary<string, string>
        {
            ["os"] = Environment.OSVersion.VersionString,
            ["runtime"] = Environment.Version.ToString(),
            ["arch"] = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString(),
            ["probe_version"] = typeof(Program).Assembly.GetName().Version?.ToString() ?? "unknown",
        };
        string text = DiagnosticsReport.Build(store, extra);
        string? path = OptionValue(args, "--out");
        if (path is not null) DiagnosticsReport.Write(store, path, extra);
        Console.Write(text);
        if (path is not null) Console.WriteLine($"written_to={path}");
        return 0;
    }

    /// <summary>
    /// The soak: copy things through the real clipboard for a while, then report what grew.
    /// Short by design, because a hosted runner will not hold a job for 72 hours; the long one
    /// runs on his machine.
    /// </summary>
    private static int Soak(ItemStore store, int minutes, string? reportPath)
    {
        var process = Process.GetCurrentProcess();
        var reader = new ClipboardReader();
        var service = new CaptureService(store, Array.Empty<string>());

        // WPF's imaging stack and a good deal of the runtime hand native handles to the
        // finalizer. Counting without collecting measures the finalizer falling behind, not a
        // leak, so every sample is taken after a collect.
        int HandlesNow()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            process.Refresh();
            return process.HandleCount;
        }

        process.Refresh();
        int handlesAtStart = process.HandleCount;
        long memoryAtStart = process.WorkingSet64;
        long rowsAtStart = store.Count();

        int WritePhase(int count)
        {
            int before = HandlesNow();
            for (int i = 0; i < count; i++)
            {
                ClipboardWriter.SetText("SOAKW-" + Guid.NewGuid().ToString("N")[..8] + " the quick brown fox");
                Thread.Sleep(40);
            }
            int after = HandlesNow();
            Console.WriteLine($"phase_write handles_before={before} handles_after={after} (after a collect) delta={after - before} copies={count}");
            return after - before;
        }

        int readTailGrowth = 0;
        int ReadPhase(int count)
        {
            int before = HandlesNow();
            int growthAtThreeQuarters = -1;
            for (int i = 0; i < count; i++)
            {
                reader.ReadInto(service);
                Thread.Sleep(40);
                if ((i + 1) % 60 == 0)
                {
                    int sampled = HandlesNow();
                    if ((i + 1) * 4 >= count * 3) growthAtThreeQuarters = sampled - before;
                    Console.WriteLine($"phase_read_at_{i + 1}={sampled} growth={sampled - before}");
                }
            }
            int after = HandlesNow();
            readTailGrowth = growthAtThreeQuarters < 0 ? 0 : after - before - growthAtThreeQuarters;
            Console.WriteLine($"phase_read handles_before={before} handles_after={after} (after a collect) delta={after - before} tail_growth={readTailGrowth} reads={count}");
            return after - before;
        }

        int MixedPhase(int count)
        {
            process.Refresh();
            int before = process.HandleCount;
            int images = 0;
            for (int i = 0; i < count; i++)
            {
                if (i % 20 == 19)
                {
                    if (ClipboardWriter.SetImage(TinyPng((byte)(i % 256), 0x40, 0x90)).Ok) images++;
                }
                else
                {
                    ClipboardWriter.SetText("SOAKM-" + Guid.NewGuid().ToString("N")[..8] + " the quick brown fox");
                }
                Thread.Sleep(150);
                reader.ReadInto(service);
                Thread.Sleep(50);
            }
            int after = HandlesNow();
            Console.WriteLine($"phase_mixed handles_before={before} handles_after={after} (after a collect) delta={after - before} copies={count} images={images}");
            return after - before;
        }

        // A read that is refused by the ignore list never touches the payload or the store, so
        // it separates the clipboard path from the storage path.
        int ReadSkippedPhase(int count)
        {
            string ownExe = Path.GetFileName(Environment.ProcessPath) ?? "gxcbprobe.exe";
            var skipping = new CaptureService(store, new[] { ownExe });
            process.Refresh();
            int before = process.HandleCount;
            for (int i = 0; i < count; i++)
            {
                reader.ReadInto(skipping);
                Thread.Sleep(40);
            }
            int after = HandlesNow();
            Console.WriteLine($"phase_read_skipped handles_before={before} handles_after={after} (after a collect) delta={after - before} reads={count}");
            return after - before;
        }

        int StorePhase(int count)
        {
            process.Refresh();
            int before = process.HandleCount;
            for (int i = 0; i < count; i++)
            {
                string body = "SOAKS-" + Guid.NewGuid().ToString("N")[..10] + " the quick brown fox";
                service.Accept(new ClipboardFacts { SourceExe = "soak.exe" }, () => new CapturedItem
                {
                    Kind = ItemKind.Text,
                    Body = body,
                    Preview = body,
                    SourceExe = "soak.exe",
                });
                Thread.Sleep(40);
            }
            int after = HandlesNow();
            Console.WriteLine($"phase_store handles_before={before} handles_after={after} (after a collect) delta={after - before} inserts={count}");
            return after - before;
        }

        // The image path is the one that uses WPF's imaging stack, so it gets its own phases:
        // encoding a picture, then putting one on the clipboard and reading it back.
        int EncodePhase(int count)
        {
            process.Refresh();
            int before = process.HandleCount;
            for (int i = 0; i < count; i++)
            {
                TinyPng((byte)(i % 256), 0x40, 0x90);
                Thread.Sleep(20);
            }
            int after = HandlesNow();
            Console.WriteLine($"phase_encode handles_before={before} handles_after={after} (after a collect) delta={after - before} encodes={count}");
            return after - before;
        }

        int imageTailGrowth = 0;
        int ImagePhase(int count)
        {
            int before = HandlesNow();
            int growthBeforeLastTen = -1;
            for (int i = 0; i < count; i++)
            {
                ClipboardWriter.SetImage(TinyPng((byte)(i % 256), 0x40, 0x90));
                Thread.Sleep(60);
                reader.ReadInto(service);
                Thread.Sleep(60);
                if ((i + 1) % 10 == 0)
                {
                    int now = HandlesNow();
                    if (i + 1 == count - 10) growthBeforeLastTen = now - before;
                    // WPF's imaging stack hands its native objects to the finalizer, so a count
                    // that drops after a collect is deferred, not leaked. This is the test.
                    int afterGc = HandlesNow();
                    Console.WriteLine($"phase_image_at_{i + 1}={now} growth={now - before} after_gc={afterGc} growth_after_gc={afterGc - before}");
                }
            }
            int after = HandlesNow();
            imageTailGrowth = growthBeforeLastTen < 0 ? 0 : after - before - growthBeforeLastTen;
            Console.WriteLine($"phase_image handles_before={before} handles_after={after} (after a collect) delta={after - before} tail_growth={imageTailGrowth} images={count}");
            return after - before;
        }

        int encodeDelta = 0;
        int imageDelta = 0;
        int writeDelta = 0;
        int readDelta = 0;
        int skippedDelta = 0;
        int storeDelta = 0;
        int mixedDelta = 0;

        if (minutes > 10)
        {
            // The long soak: one loop for hours, a line in the report every ten minutes, and the
            // verdict from the plan - no growth beyond 20 handles after the first hour.
            int? handlesAfterFirstHour = null;
            int hourCopies = 0;
            var longRun = Stopwatch.StartNew();
            var nextReport = TimeSpan.Zero;
            while (longRun.Elapsed < TimeSpan.FromMinutes(minutes))
            {
                if (hourCopies % 20 == 19)
                {
                    ClipboardWriter.SetImage(TinyPng((byte)(hourCopies % 256), 0x40, 0x90));
                }
                else
                {
                    ClipboardWriter.SetText("SOAKL-" + Guid.NewGuid().ToString("N")[..8] + " the quick brown fox");
                }
                Thread.Sleep(150);
                reader.ReadInto(service);
                hourCopies++;
                Thread.Sleep(50);

                if (handlesAfterFirstHour is null && longRun.Elapsed >= TimeSpan.FromHours(1))
                {
                    handlesAfterFirstHour = HandlesNow();
                    Console.WriteLine($"handles_after_first_hour={handlesAfterFirstHour}");
                    WriteReportLine(reportPath, longRun.Elapsed, hourCopies, process.HandleCount, process.WorkingSet64, store);
                    nextReport = longRun.Elapsed + TimeSpan.FromMinutes(10);
                }
                else if (longRun.Elapsed >= nextReport)
                {
                    int sampled = HandlesNow();
                    WriteReportLine(reportPath, longRun.Elapsed, hourCopies, sampled, process.WorkingSet64, store);
                    Console.WriteLine($"soak_tick copies={hourCopies} handles={sampled} rows={store.Count()}");
                    nextReport = longRun.Elapsed + TimeSpan.FromMinutes(10);
                }
            }

            int finalHandles = HandlesNow();
            mixedDelta = handlesAfterFirstHour is { } first ? finalHandles - first : finalHandles - handlesAtStart;
            Console.WriteLine($"long_soak copies={hourCopies} handles_after_first_hour={(handlesAfterFirstHour?.ToString() ?? "not reached")} handles_at_end={finalHandles} growth_after_first_hour={mixedDelta}");
        }
        else
        {
            writeDelta = WritePhase(120);
            readDelta = ReadPhase(240);
            skippedDelta = ReadSkippedPhase(120);
            storeDelta = StorePhase(120);
            encodeDelta = EncodePhase(30);
            imageDelta = ImagePhase(30);
            int mixedCopies = Math.Max(20, minutes * 100);
            mixedDelta = MixedPhase(mixedCopies);
        }

        process.Refresh();
        int handlesAtEnd = process.HandleCount;
        long memoryAtEnd = process.WorkingSet64;
        long rowsAtEnd = store.Count();
        string integrity = store.IntegrityCheck();
        int orphans = store.CountOrphanFiles();

        Console.WriteLine($"soak_minutes={minutes} rows_before={rowsAtStart} rows_after={rowsAtEnd}");
        Console.WriteLine($"handles_before={handlesAtStart} handles_after={handlesAtEnd} delta={handlesAtEnd - handlesAtStart}");
        Console.WriteLine(FormattableString.Invariant($"memory_before_mb={memoryAtStart / 1048576.0:F1} memory_after_mb={memoryAtEnd / 1048576.0:F1}"));
        Console.WriteLine($"integrity={integrity} orphan_files={orphans}");

        // The short soak asserts what is true and useful: with the finalizer given its chance,
        // the tail of each phase adds nothing. The absolute budget (12 per phase here, the plan's
        // 20 after the first hour) belongs to the long soak, set from his 72-hour numbers, not
        // chosen to make tonight green.
        bool ok = integrity.Equals("ok", StringComparison.OrdinalIgnoreCase)
                  && orphans == 0
                  && (minutes > 10
                      ? mixedDelta <= 20
                      : readTailGrowth == 0 && imageTailGrowth == 0 && writeDelta == 0 && skippedDelta == 0 && storeDelta <= 1);
        Console.WriteLine(ok ? "soak: PASS" : "soak: FAIL");
        return ok ? 0 : 1;
    }

    /// <summary>One line every ten minutes, so a crash at hour 60 still leaves 59 hours of evidence.</summary>
    private static void WriteReportLine(string? path, TimeSpan elapsed, int copies, int handles, long memory, ItemStore store)
    {
        if (string.IsNullOrEmpty(path)) return;
        string line = FormattableString.Invariant(
            $"{DateTimeOffset.Now:O} elapsed_minutes={elapsed.TotalMinutes:F0} copies={copies} handles={handles} working_set_mb={memory / 1048576.0:F1} rows={store.Count()} integrity={store.IntegrityCheck()} orphans={store.CountOrphanFiles()}");
        try
        {
            File.AppendAllText(path, line + Environment.NewLine);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"report_line_failed={error.Message}");
        }
    }

    private static string? OptionValue(List<string> args, string name)
    {
        int index = args.IndexOf(name);
        return index >= 0 && index + 1 < args.Count ? args[index + 1] : null;
    }

    private static bool WaitForRow(ItemStore store, string marker, int timeoutMs)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.ElapsedMilliseconds < timeoutMs)
        {
            foreach (var row in store.Recent(20))
            {
                if (row.Preview.Contains(marker, StringComparison.Ordinal)) return true;
            }
            Thread.Sleep(50);
        }
        return false;
    }

    private static bool FileHasText(string path, string text)
    {
        if (!File.Exists(path)) return false;
        byte[] bytes;
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (var buffer = new MemoryStream())
        {
            stream.CopyTo(buffer);
            bytes = buffer.ToArray();
        }
        byte[] needle = System.Text.Encoding.UTF8.GetBytes(text);
        return bytes.AsSpan().IndexOf(needle) >= 0 ||
               bytes.AsSpan().IndexOf(System.Text.Encoding.Unicode.GetBytes(text)) >= 0;
    }

    /// <summary>A 1x1 picture in the colour asked for, as the bytes a clipboard would carry.</summary>
    private static byte[] TinyPng(byte r, byte g, byte b)
    {
        var dib = new byte[40 + 4];
        BitConverter.GetBytes(40).CopyTo(dib, 0);
        BitConverter.GetBytes(1).CopyTo(dib, 4);
        BitConverter.GetBytes(1).CopyTo(dib, 8);
        BitConverter.GetBytes((short)1).CopyTo(dib, 12);
        BitConverter.GetBytes((short)32).CopyTo(dib, 14);
        BitConverter.GetBytes(4).CopyTo(dib, 20);
        dib[40] = b;
        dib[41] = g;
        dib[42] = r;
        dib[43] = 0xFF;
        var encoded = DibImage.TryEncode(dib);
        if (encoded is null) throw new InvalidOperationException("the test picture could not be encoded");
        return encoded.Png;
    }

    private static ItemRecord? InsertPicture(ItemStore store, CaptureService service, string exe, byte r, byte g, byte b)
    {
        var item = ImageItem(r, g, b);
        item.SourceExe = exe;
        var outcome = service.Accept(new ClipboardFacts { SourceExe = exe }, () => item);
        if (outcome.Id is null) return null;
        return store.Get(outcome.Id.Value);
    }

    private static CapturedItem ImageItem(byte r, byte g, byte b)
    {
        byte[] png = TinyPng(r, g, b);
        var encoded = DibImage.FromPng(png);
        return new CapturedItem
        {
            Kind = ItemKind.Image,
            Body = string.Empty,
            Preview = "picture",
            ImagePng = png,
            Thumb = encoded?.Thumbnail,
            ImageWidth = encoded?.Width ?? 1,
            ImageHeight = encoded?.Height ?? 1,
        };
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
