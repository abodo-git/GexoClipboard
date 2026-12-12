using System;
using System.IO;

namespace GexoClipboard.App;

/// <summary>
/// Start with Windows, the one thing the app cannot do inside its own folder: a shortcut in the
/// user's Startup folder. No registry, no service, no administrator rights, and turning it off
/// deletes the same file it created.
/// </summary>
public static class Autostart
{
    public static string ShortcutPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Startup),
        "GexoClipboard.lnk");

    public static bool IsEnabled() => File.Exists(ShortcutPath);

    public static bool Enable(out string message)
    {
        string exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "GexoClipboard.exe");
        if (!File.Exists(exe))
        {
            message = $"the program could not find itself at {exe}";
            return false;
        }

        try
        {
            Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null)
            {
                message = "this Windows has no shortcut support available";
                return false;
            }

            dynamic shell = Activator.CreateInstance(shellType)!;
            dynamic shortcut = shell.CreateShortcut(ShortcutPath);
            shortcut.TargetPath = exe;
            shortcut.WorkingDirectory = Path.GetDirectoryName(exe) ?? AppContext.BaseDirectory;
            shortcut.Description = "GexoClipboard";
            shortcut.Save();
            message = $"shortcut written to {ShortcutPath}";
            return true;
        }
        catch (Exception error)
        {
            message = $"the shortcut could not be written: {error.Message}";
            return false;
        }
    }

    public static bool Disable(out string message)
    {
        try
        {
            if (!File.Exists(ShortcutPath))
            {
                message = "there was no shortcut to remove";
                return true;
            }
            File.Delete(ShortcutPath);
            message = $"shortcut removed from {ShortcutPath}";
            return true;
        }
        catch (Exception error)
        {
            message = $"the shortcut could not be removed: {error.Message}";
            return false;
        }
    }
}
