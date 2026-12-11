using GexoClipboard.Core;
using GexoClipboard.Store;
using Xunit;

namespace GexoClipboard.Store.Tests;

/// <summary>
/// The promise the whole app rests on, proven through the real store: a copy that
/// carries any of the exclusion flags leaves no row, no image file and no temporary
/// file behind. The assertions query the database and list the images folder rather
/// than inspecting the policy object, so any layer below the check that started
/// writing would fail this test loudly.
/// </summary>
public class ExclusionEndToEndTests
{
    private static void AssertNothingWasStored(TempStore temp)
    {
        Assert.Equal(0, temp.Store.Count());
        Assert.Equal(0, temp.Store.Stats().Items);
        Assert.Empty(temp.ImageFiles());
        Assert.Empty(temp.Store.Recent(10));
        Assert.Empty(temp.Store.Search("secret", 10));
    }

    private static ClipboardFacts FactsFor(string which, string exe = "keepass.exe")
    {
        var facts = new ClipboardFacts { SourceExe = exe };
        return which switch
        {
            "exclude" => facts with { HasExcludeFromMonitor = true },
            "viewer" => facts with { HasViewerIgnore = true },
            "history" => facts with { CanIncludeInHistory = 0 },
            "cloud" => facts with { CanUploadToCloud = 0 },
            "all" => facts with
            {
                HasExcludeFromMonitor = true,
                HasViewerIgnore = true,
                CanIncludeInHistory = 0,
                CanUploadToCloud = 0,
            },
            "clean" => facts,
            _ => throw new ArgumentOutOfRangeException(nameof(which)),
        };
    }

    [Theory]
    [InlineData("exclude")]
    [InlineData("viewer")]
    [InlineData("history")]
    [InlineData("cloud")]
    [InlineData("all")]
    public void AFlaggedCopyStoresNothingAndIsNeverRead(string which)
    {
        using var temp = new TempStore();
        var service = new CaptureService(temp.Store, Array.Empty<string>());
        bool payloadRead = false;

        var outcome = service.Accept(FactsFor(which), () =>
        {
            payloadRead = true;
            return Items.Image(new byte[] { 1, 2, 3, 4, 5 }, new byte[] { 9, 9 }, "keepass.exe");
        });

        Assert.True(outcome.Skipped);
        Assert.False(payloadRead);   // the content was never read, so it cannot be stored
        AssertNothingWasStored(temp);
    }

    [Theory]
    [InlineData("exclude")]
    [InlineData("viewer")]
    [InlineData("history")]
    [InlineData("cloud")]
    public void AFlaggedTextCopyStoresNothing(string which)
    {
        using var temp = new TempStore();
        var service = new CaptureService(temp.Store, Array.Empty<string>());

        var outcome = service.Accept(FactsFor(which), () => Items.Text("secret hunter2", "keepass.exe"));

        Assert.True(outcome.Skipped);
        AssertNothingWasStored(temp);
    }

    [Fact]
    public void EveryCombinationOfTheFourFlagsStoresNothing()
    {
        for (int mask = 1; mask < 16; mask++)
        {
            using var temp = new TempStore();
            var service = new CaptureService(temp.Store, Array.Empty<string>());
            var facts = new ClipboardFacts
            {
                HasExcludeFromMonitor = (mask & 1) != 0,
                HasViewerIgnore = (mask & 2) != 0,
                CanIncludeInHistory = (mask & 4) != 0 ? 0u : null,
                CanUploadToCloud = (mask & 8) != 0 ? 0u : null,
                SourceExe = "keepass.exe",
            };

            var outcome = service.Accept(facts, () => Items.Image(new byte[] { 1 }, new byte[] { 2 }));

            Assert.True(outcome.Skipped, $"mask {mask} was captured");
            AssertNothingWasStored(temp);
        }
    }

    [Fact]
    public void AnIgnoredProgramStoresNothingEvenWhenTheFlagsAreClean()
    {
        using var temp = new TempStore();
        var service = new CaptureService(temp.Store, new[] { "mstsc.exe" });

        var outcome = service.Accept(
            new ClipboardFacts { SourceExe = "mstsc.exe" },
            () => Items.Text("a password typed on the other machine", "mstsc.exe"));

        Assert.Equal(CaptureDecision.SkipIgnoreList, outcome.Decision);
        AssertNothingWasStored(temp);
    }

    [Fact]
    public void TheIgnoreListIsCheckedAgainAgainstTheItemThatWasRead()
    {
        // Defence in depth: a caller that hands over clean facts but an item from an
        // ignored program still cannot get a row written.
        using var temp = new TempStore();
        var service = new CaptureService(temp.Store, new[] { "keepass.exe" });

        var outcome = service.Accept(
            new ClipboardFacts { SourceExe = string.Empty },
            () => Items.Text("secret", "keepass.exe"));

        Assert.True(outcome.Skipped);
        AssertNothingWasStored(temp);
    }

    [Fact]
    public void TheSameCopyWithoutAFlagIsStoredSoTheTestIsNotEmpty()
    {
        using var temp = new TempStore();
        var service = new CaptureService(temp.Store, Array.Empty<string>());

        var outcome = service.Accept(FactsFor("clean", "notepad.exe"), () => Items.Text("ordinary text"));

        Assert.True(outcome.Recorded);
        Assert.Equal(1, temp.Store.Count());
    }

    [Fact]
    public void TheDefaultIgnoreListProtectsRemoteDesktopWithoutAnySetup()
    {
        using var temp = new TempStore();
        var service = new CaptureService(temp.Store);   // defaults, no explicit list

        var outcome = service.Accept(
            new ClipboardFacts { SourceExe = "vmconnect.exe" },
            () => Items.Text("copied from the hyper-v console"));

        Assert.Equal(CaptureDecision.SkipIgnoreList, outcome.Decision);
        AssertNothingWasStored(temp);
    }
}
