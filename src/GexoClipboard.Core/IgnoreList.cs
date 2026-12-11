namespace GexoClipboard.Core;

/// <summary>
/// The per-application ignore list. An entry is either an executable name
/// ("keepass.exe") or a full path; names match case-insensitively against the
/// process that owns the clipboard, paths against its full image path.
/// </summary>
public static class IgnoreList
{
    /// <summary>
    /// Remote desktop and virtual machine consoles forward another machine's
    /// clipboard, so anything copied there is captured twice and out of context.
    /// They are on the list from the first run; he can remove them.
    /// </summary>
    public static IReadOnlyList<string> Defaults { get; } = new[]
    {
        "mstsc.exe",         // Remote Desktop Connection
        "vmconnect.exe",     // Hyper-V console
        "vmware.exe",        // VMware Workstation console
        "vmrc.exe",          // VMware Remote Console
        "VirtualBoxVM.exe",  // VirtualBox console
        "wfica32.exe",       // Citrix Workspace
    };

    /// <summary>Trims, lowercases and de-duplicates entries, dropping empty ones.</summary>
    public static List<string> Normalize(IEnumerable<string>? entries)
    {
        var result = new List<string>();
        if (entries is null) return result;
        foreach (var raw in entries)
        {
            if (raw is null) continue;
            var entry = raw.Trim().ToLowerInvariant();
            if (entry.Length == 0) continue;
            if (!result.Contains(entry)) result.Add(entry);
        }
        return result;
    }

    public static bool Matches(IReadOnlyList<string> entries, string? exeName, string? fullPath)
    {
        if (entries is null || entries.Count == 0) return false;

        var exe = BaseName(exeName).ToLowerInvariant();
        var path = (fullPath ?? string.Empty).ToLowerInvariant();
        var pathBase = BaseName(fullPath).ToLowerInvariant();

        foreach (var entry in entries)
        {
            var normalized = entry.Trim().ToLowerInvariant();
            if (normalized.Length == 0) continue;

            if (normalized.Contains('\\') || normalized.Contains('/'))
            {
                if (path.Length > 0 && path == normalized) return true;
                // A path entry also matches on its executable name, so a moved
                // installation keeps being ignored.
                if (exe.Length > 0 && BaseName(normalized).Equals(exe, StringComparison.Ordinal)) return true;
            }
            else
            {
                if (exe.Length > 0 && normalized == exe) return true;
                if (pathBase.Length > 0 && normalized == pathBase) return true;
            }
        }
        return false;
    }

    public static string BaseName(string? path)
    {
        if (string.IsNullOrEmpty(path)) return string.Empty;
        var cut = path.LastIndexOfAny(new[] { '\\', '/' });
        return cut < 0 ? path : path[(cut + 1)..];
    }
}
