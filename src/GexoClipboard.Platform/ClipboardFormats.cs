using System.Runtime.InteropServices;

namespace GexoClipboard.Platform;

/// <summary>
/// The registered clipboard format names this program cares about. Registering the
/// same name gives every program the same id, which is how password managers and
/// history tools agree on the exclusion flags (section 3 of the plan).
/// </summary>
public static class ClipboardFormats
{
    public const string ExcludeFromMonitorName = "ExcludeClipboardContentFromMonitorProcessing";
    public const string ViewerIgnoreName = "Clipboard Viewer Ignore";
    public const string CanIncludeInHistoryName = "CanIncludeInClipboardHistory";
    public const string CanUploadToCloudName = "CanUploadToCloudClipboard";
    public const string HtmlFormatName = "HTML Format";
    public const string UrlName = "UniformResourceLocatorW";
    public const string PngName = "PNG";

    private static readonly Dictionary<string, uint> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object Gate = new();

    public static uint Register(string name)
    {
        lock (Gate)
        {
            if (Cache.TryGetValue(name, out uint cached)) return cached;
            uint id = NativeMethods.RegisterClipboardFormatW(name);
            Cache[name] = id;
            return id;
        }
    }

    public static uint ExcludeFromMonitor => Register(ExcludeFromMonitorName);
    public static uint ViewerIgnore => Register(ViewerIgnoreName);
    public static uint CanIncludeInHistory => Register(CanIncludeInHistoryName);
    public static uint CanUploadToCloud => Register(CanUploadToCloudName);
    public static uint HtmlFormat => Register(HtmlFormatName);
    public static uint Url => Register(UrlName);
    public static uint Png => Register(PngName);
}
