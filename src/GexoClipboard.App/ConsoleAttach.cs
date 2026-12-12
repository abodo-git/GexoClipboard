using System.IO;
using System.Runtime.InteropServices;

namespace GexoClipboard.App;

/// <summary>
/// A windowed program has no console, so the measurement harness attaches to the one that
/// started it and writes there. Without this the numbers would go nowhere.
/// </summary>
internal static class ConsoleAttach
{
    private const int AttachParentProcess = -1;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(int processId);

    public static void Attach()
    {
        AttachConsole(AttachParentProcess);
        var standardOutput = Console.OpenStandardOutput();
        if (standardOutput == Stream.Null) return;
        Console.SetOut(new StreamWriter(standardOutput) { AutoFlush = true });
        var standardError = Console.OpenStandardError();
        if (standardError != Stream.Null)
        {
            Console.SetError(new StreamWriter(standardError) { AutoFlush = true });
        }
    }
}
