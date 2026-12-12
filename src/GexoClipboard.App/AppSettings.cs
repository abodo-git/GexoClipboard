using System.IO;
using System.Text.Json;
using GexoClipboard.Core;
using GexoClipboard.Store;

namespace GexoClipboard.App;

/// <summary>
/// What he can change: the hotkey and the ignore list. Stored as JSON beside the
/// database, so a corrupt database does not take his settings with it.
/// </summary>
public sealed class AppSettings
{
    public string Hotkey { get; set; } = HotkeyBindingText;

    public List<string> IgnoreList { get; set; } = new();

    /// <summary>
    /// Create the palette window hidden at startup so the first press of the day does not pay
    /// WPF's cold start. Costs about 160 ms at login and saves up to a second on that press,
    /// mostly on a machine that has just booted. On by default; he can turn it off.
    /// </summary>
    public bool WarmPaletteOnStart { get; set; } = true;

    public static string HotkeyBindingText => "Ctrl+Shift+Alt+V";

    public static AppSettings Load(StorePaths paths)
    {
        string file = Path.Combine(paths.Root, "settings.json");
        try
        {
            if (File.Exists(file))
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(file));
                if (loaded is not null)
                {
                    if (loaded.IgnoreList.Count == 0) loaded.IgnoreList = GexoClipboard.Core.IgnoreList.Defaults.ToList();
                    return loaded;
                }
            }
        }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException)
        {
            // A broken settings file must not stop the app; defaults are fine.
        }

        var fresh = new AppSettings { IgnoreList = GexoClipboard.Core.IgnoreList.Defaults.ToList() };
        fresh.Save(paths);
        return fresh;
    }

    public void Save(StorePaths paths)
    {
        try
        {
            File.WriteAllText(Path.Combine(paths.Root, "settings.json"),
                JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Nothing to do: the app keeps running with what it has in memory.
        }
    }
}
