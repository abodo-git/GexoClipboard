using System;
using System.Collections.Generic;
using System.IO;
using GexoClipboard.Store;

namespace GexoClipboard.Probe;

/// <summary>
/// The device pass, as one command: four checks that need a person in front of the screen,
/// asked one at a time with the instruction on screen, so his part is a couple of lines he can
/// run without thinking rather than a session with a checklist document.
///
/// Nothing here pretends to measure anything. It records what he saw, writes it down with a
/// timestamp, and says which checks did not pass, so a failure has somewhere to live.
/// </summary>
internal static class DeviceChecks
{
    private sealed record Check(string Name, string Setup, string Question, string Expected);

    private static readonly Check[] Checks =
    {
        new(
            "focus_return_three_apps",
            "Open three windows you use: Notepad, a browser, and File Explorer. Leave GexoClipboard running in the tray.",
            "For each of the three: click into it, press the hotkey, pick an entry with Enter, and check the caret went back to that same window. Did all three give focus back?",
            "Enter puts the entry on the clipboard and the window you came from keeps the caret."),
        new(
            "focus_return_elevated",
            "Open Notepad as administrator (right-click, Run as administrator) and click into it.",
            "Press the hotkey, pick an entry with Enter. Did focus come back to the elevated Notepad, or did the palette stay in front?",
            "Focus returns to the elevated window. If it does not, that is a Windows limitation worth knowing, not a crash."),
        new(
            "dpi_two_monitors",
            "If you have a second monitor, set the two at different scaling (for example 100% and 150% in Settings, Display).",
            "Open the palette on each screen in turn. Was the text sharp and the layout right on both, with nothing cut off?",
            "The palette is crisp and fully visible at every scale, on both monitors."),
        new(
            "arabic_and_rtl",
            "Copy an Arabic sentence, for example: هذا اختبار للغة العربية",
            "Open the palette and type a few Arabic letters. Did the Arabic entry and your typed text show correctly, right to left, with no boxes or reversed letters?",
            "Arabic renders correctly in the list and in the search box."),
        new(
            "tray_menu",
            "Find the GexoClipboard icon in the tray, near the clock (it may be behind the arrow).",
            "Right-click it. Did the menu appear with Open, Settings, Pause and Quit, and did Open bring up the palette?",
            "The tray menu opens and its items work."),
    };

    public static int Run(ItemStore store, string? outPath, bool interactive)
    {
        var lines = new List<string> { $"device checks {DateTimeOffset.Now:O}" };

        if (!interactive)
        {
            Console.WriteLine("device: these checks need a person at the screen, so this run only lists them.");
            foreach (var check in Checks)
            {
                Console.WriteLine($"check={check.Name}");
                Console.WriteLine($"  setup:    {check.Setup}");
                Console.WriteLine($"  question: {check.Question}");
                Console.WriteLine($"  expected: {check.Expected}");
            }
            Console.WriteLine("device: run the same command in a normal terminal on your machine to go through them.");
            return 0;
        }

        Console.WriteLine("GexoClipboard device pass");
        Console.WriteLine("Five checks, one at a time. Type y or n and press Enter after each. Ctrl+C stops here.");
        Console.WriteLine();

        int failed = 0;
        foreach (var check in Checks)
        {
            Console.WriteLine(new string('-', 70));
            Console.WriteLine(check.Name.Replace('_', ' ').ToUpperInvariant());
            Console.WriteLine();
            Console.WriteLine(check.Setup);
            Console.WriteLine();
            Console.WriteLine(check.Question);
            Console.WriteLine();
            Console.WriteLine($"expected: {check.Expected}");
            Console.Write("y/n: ");

            string? answer = Console.ReadLine()?.Trim().ToLowerInvariant();
            bool passed = answer is "y" or "yes";
            if (!passed) failed++;
            lines.Add($"{check.Name}={(passed ? "pass" : "fail")} answer={answer ?? "none"}");
            Console.WriteLine(passed ? "recorded: pass" : "recorded: fail");
            Console.WriteLine();
        }

        lines.Add($"failures={failed}");
        string report = string.Join(Environment.NewLine, lines);
        if (!string.IsNullOrEmpty(outPath))
        {
            File.WriteAllText(outPath, report + Environment.NewLine);
            Console.WriteLine($"written to {outPath}");
        }
        Console.WriteLine(report);
        Console.WriteLine(failed == 0
            ? "device: every check passed."
            : $"device: {failed} check(s) did not pass, and each one is written down above.");
        return failed == 0 ? 0 : 1;
    }
}
