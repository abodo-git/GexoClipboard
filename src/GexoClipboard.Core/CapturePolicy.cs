namespace GexoClipboard.Core;

/// <summary>
/// What the clipboard reports about a copy, before any content is read.
/// </summary>
/// <remarks>
/// The four exclusion formats are the point of this type. A password manager
/// sets one or more of them so that history tools skip the copy, and the
/// decision has to be made from these facts alone, so the secret is never read
/// into this process. Section 3 of the plan.
/// </remarks>
public sealed record ClipboardFacts
{
    /// <summary>Data under <c>ExcludeClipboardContentFromMonitorProcessing</c>.</summary>
    public bool HasExcludeFromMonitor { get; init; }

    /// <summary>Data under <c>Clipboard Viewer Ignore</c>.</summary>
    public bool HasViewerIgnore { get; init; }

    /// <summary>Value of <c>CanIncludeInClipboardHistory</c>, when the format is present.</summary>
    public uint? CanIncludeInHistory { get; init; }

    /// <summary>Value of <c>CanUploadToCloudClipboard</c>, when the format is present.</summary>
    public uint? CanUploadToCloud { get; init; }

    /// <summary>Lowercase executable name of the clipboard owner, empty when unknown.</summary>
    public string SourceExe { get; init; } = string.Empty;

    /// <summary>Full image path of the owner, used only by path-based ignore entries.</summary>
    public string SourcePath { get; init; } = string.Empty;
}

public enum CaptureDecision
{
    Capture = 0,
    SkipExcludeFlag,
    SkipViewerIgnore,
    SkipHistoryFlag,
    SkipCloudFlag,
    SkipIgnoreList,
}

public static class CapturePolicy
{
    public static string Name(CaptureDecision decision) => decision switch
    {
        CaptureDecision.Capture => "capture",
        CaptureDecision.SkipExcludeFlag => "skip_exclude_flag",
        CaptureDecision.SkipViewerIgnore => "skip_viewer_ignore",
        CaptureDecision.SkipHistoryFlag => "skip_history_flag",
        CaptureDecision.SkipCloudFlag => "skip_cloud_flag",
        CaptureDecision.SkipIgnoreList => "skip_ignore_list",
        _ => "unknown",
    };

    public static bool IsSkip(CaptureDecision decision) => decision != CaptureDecision.Capture;

    /// <summary>
    /// Decides whether a copy may be recorded. The order is deliberate: the flag
    /// checks come before the ignore list, so a flagged copy is refused even when
    /// the source program is unknown.
    /// </summary>
    public static CaptureDecision Decide(ClipboardFacts facts, IReadOnlyList<string>? ignoreList = null)
    {
        ArgumentNullException.ThrowIfNull(facts);

        // 1. ExcludeClipboardContentFromMonitorProcessing. The source asked every
        //    history tool to forget this copy.
        if (facts.HasExcludeFromMonitor) return CaptureDecision.SkipExcludeFlag;

        // 2. Clipboard Viewer Ignore, the older convention KeePass and others use.
        if (facts.HasViewerIgnore) return CaptureDecision.SkipViewerIgnore;

        // 3. CanIncludeInClipboardHistory = 0: not for local history either.
        if (facts.CanIncludeInHistory == 0) return CaptureDecision.SkipHistoryFlag;

        // 4. CanUploadToCloudClipboard = 0. A local-only tool could argue this one
        //    does not apply to it, since the source only asked not to sync. We skip
        //    anyway: the source marked the copy as not-for-redistribution, and a
        //    local store that any program running as him can read is
        //    redistribution enough. Being stricter costs one entry.
        if (facts.CanUploadToCloud == 0) return CaptureDecision.SkipCloudFlag;

        // 5. The per-application ignore list.
        if (ignoreList is { Count: > 0 } && IgnoreList.Matches(ignoreList, facts.SourceExe, facts.SourcePath))
        {
            return CaptureDecision.SkipIgnoreList;
        }

        return CaptureDecision.Capture;
    }
}
