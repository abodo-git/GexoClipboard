using System.Text;
using GexoClipboard.Core;
using Xunit;

namespace GexoClipboard.Core.Tests;

/// <summary>
/// The exclusion matrix from section 3 of the plan. Every combination of the four
/// formats, and each value of the two DWORD formats, must produce the decision the
/// plan promises. This is the test that keeps passwords out of the store, so it is
/// exhaustive rather than representative.
/// </summary>
public class CapturePolicyTests
{
    private static ClipboardFacts Clean() => new() { SourceExe = "notepad.exe" };

    [Fact]
    public void PlainCopyIsCaptured()
    {
        Assert.Equal(CaptureDecision.Capture, CapturePolicy.Decide(Clean()));
        Assert.False(CapturePolicy.IsSkip(CapturePolicy.Decide(Clean())));
    }

    [Fact]
    public void ExcludeFromMonitorSkips()
    {
        var facts = Clean() with { HasExcludeFromMonitor = true };
        var decision = CapturePolicy.Decide(facts);
        Assert.Equal(CaptureDecision.SkipExcludeFlag, decision);
        Assert.True(CapturePolicy.IsSkip(decision));
        Assert.Equal("skip_exclude_flag", CapturePolicy.Name(decision));
    }

    [Fact]
    public void ViewerIgnoreSkips()
    {
        var facts = Clean() with { HasViewerIgnore = true };
        Assert.Equal(CaptureDecision.SkipViewerIgnore, CapturePolicy.Decide(facts));
    }

    [Theory]
    [InlineData(0u, CaptureDecision.SkipHistoryFlag)]
    [InlineData(1u, CaptureDecision.Capture)]
    [InlineData(2u, CaptureDecision.Capture)]  // not a documented value: treat as allow
    public void HistoryFlag(uint value, CaptureDecision expected)
    {
        var facts = Clean() with { CanIncludeInHistory = value };
        Assert.Equal(expected, CapturePolicy.Decide(facts));
    }

    [Theory]
    [InlineData(0u, CaptureDecision.SkipCloudFlag)]
    [InlineData(1u, CaptureDecision.Capture)]
    public void CloudFlag(uint value, CaptureDecision expected)
    {
        var facts = Clean() with { CanUploadToCloud = value };
        Assert.Equal(expected, CapturePolicy.Decide(facts));
    }

    [Fact]
    public void EveryCombinationOfTheFourFlagsSkips()
    {
        for (int mask = 1; mask < 16; mask++)
        {
            var facts = new ClipboardFacts
            {
                HasExcludeFromMonitor = (mask & 1) != 0,
                HasViewerIgnore = (mask & 2) != 0,
                CanIncludeInHistory = (mask & 4) != 0 ? 0u : null,
                CanUploadToCloud = (mask & 8) != 0 ? 0u : null,
                SourceExe = "notepad.exe",
            };
            Assert.True(CapturePolicy.IsSkip(CapturePolicy.Decide(facts)), $"mask {mask} was captured");
        }
    }

    [Fact]
    public void ExplicitAllowOnBothDwordsCaptures()
    {
        var facts = Clean() with { CanIncludeInHistory = 1, CanUploadToCloud = 1 };
        Assert.Equal(CaptureDecision.Capture, CapturePolicy.Decide(facts));
    }

    [Fact]
    public void TheFlagWinsOverAnUnknownSource()
    {
        var facts = new ClipboardFacts { HasExcludeFromMonitor = true };
        Assert.Equal(CaptureDecision.SkipExcludeFlag, CapturePolicy.Decide(facts));
    }

    [Fact]
    public void IgnoreListMatchesTheSourceProgram()
    {
        var list = new List<string> { "keepass.exe", "C:\\Tools\\Bank.exe" };
        Assert.Equal(CaptureDecision.SkipIgnoreList,
            CapturePolicy.Decide(Clean() with { SourceExe = "keepass.exe" }, list));
        Assert.Equal(CaptureDecision.Capture,
            CapturePolicy.Decide(Clean(), list));
        Assert.Equal(CaptureDecision.SkipIgnoreList,
            CapturePolicy.Decide(Clean() with { SourceExe = "bank.exe", SourcePath = "C:\\Tools\\Bank.exe" }, list));
    }

    [Fact]
    public void AnIgnoredProgramWithAFlagReportsTheFlag()
    {
        // Both apply; the flag is the more specific reason and must be reported.
        var facts = Clean() with { SourceExe = "keepass.exe", HasViewerIgnore = true };
        Assert.Equal(CaptureDecision.SkipViewerIgnore,
            CapturePolicy.Decide(facts, new List<string> { "keepass.exe" }));
    }

    [Fact]
    public void EveryDecisionHasAName()
    {
        Assert.Equal("capture", CapturePolicy.Name(CaptureDecision.Capture));
        Assert.Equal("skip_viewer_ignore", CapturePolicy.Name(CaptureDecision.SkipViewerIgnore));
        Assert.Equal("skip_history_flag", CapturePolicy.Name(CaptureDecision.SkipHistoryFlag));
        Assert.Equal("skip_cloud_flag", CapturePolicy.Name(CaptureDecision.SkipCloudFlag));
        Assert.Equal("skip_ignore_list", CapturePolicy.Name(CaptureDecision.SkipIgnoreList));
    }
}

public class IgnoreListTests
{
    [Fact]
    public void DefaultsCoverRemoteAndVirtualMachineConsoles()
    {
        Assert.True(IgnoreList.Matches(IgnoreList.Defaults, "mstsc.exe", null));
        Assert.True(IgnoreList.Matches(IgnoreList.Defaults, "MSTSC.EXE", null));
        Assert.True(IgnoreList.Matches(IgnoreList.Defaults, "vmconnect.exe", null));
        Assert.True(IgnoreList.Matches(IgnoreList.Defaults, "VirtualBoxVM.exe", null));
        Assert.True(IgnoreList.Matches(IgnoreList.Defaults, null,
            "C:\\Program Files\\Oracle\\VirtualBox\\VirtualBoxVM.exe"));
        Assert.False(IgnoreList.Matches(IgnoreList.Defaults, "notepad.exe", "C:\\Windows\\notepad.exe"));
    }

    [Fact]
    public void NamesMatchCaseInsensitivelyOnTheBaseName()
    {
        var list = new List<string> { "KeePass.EXE" };
        Assert.True(IgnoreList.Matches(list, "keepass.exe",
            "C:\\Program Files\\KeePass Password Safe\\KeePass.exe"));
        Assert.False(IgnoreList.Matches(list, "keepassxc.exe", null));
    }

    [Fact]
    public void APathEntryMatchesThePathAndItsName()
    {
        var list = new List<string> { "C:\\Tools\\Secret\\vault.exe" };
        Assert.True(IgnoreList.Matches(list, "vault.exe", "C:\\Tools\\Secret\\vault.exe"));
        Assert.True(IgnoreList.Matches(list, "vault.exe", "D:\\Moved\\vault.exe"));
        Assert.False(IgnoreList.Matches(list, "other.exe", "C:\\Tools\\Secret\\other.exe"));
    }

    [Fact]
    public void EntriesAreTrimmedAndDeduplicated()
    {
        var list = IgnoreList.Normalize(new[] { "  keepass.exe \r\n", "KEEPASS.EXE", "" });
        Assert.Single(list);
        Assert.Equal("keepass.exe", list[0]);
    }

    [Fact]
    public void AnEmptyListMatchesNothing()
    {
        Assert.False(IgnoreList.Matches(Array.Empty<string>(), "keepass.exe", "C:\\keepass.exe"));
        Assert.False(IgnoreList.Matches(IgnoreList.Normalize(Array.Empty<string>()), "keepass.exe", null));
    }
}
