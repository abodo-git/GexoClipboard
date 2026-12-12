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

    public static bool IsEnabled() => File.Exists(ShortcutPath) && PointsAtUs(out _);

    /// <summary>What the startup shortcut actually points at, empty when it cannot be read.</summary>
    public static bool PointsAtUs(out string target)
    {
        target = string.Empty;
        if (!File.Exists(ShortcutPath)) return false;
        try
        {
            Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null) return false;
            dynamic shell = Activator.CreateInstance(shellType)!;
            dynamic shortcut = shell.CreateShortcut(ShortcutPath);
            string? path = shortcut.TargetPath as string;
            if (string.IsNullOrEmpty(path)) return false;
            target = path;
            string exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "GexoClipboard.exe");
            return string.Equals(Path.GetFullPath(path), Path.GetFullPath(exe), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception)
        {
            return false;
        }
    }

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

            // Only remove a shortcut that points at this program. One he made himself, or one
            // left by an older install pointing somewhere else, is not ours to delete.
            if (!PointsAtUs(out string target))
            {
                message = $"the startup shortcut points at {target}, not at this program, so it was left alone";
                return false;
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
