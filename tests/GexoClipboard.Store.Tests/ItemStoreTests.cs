using GexoClipboard.Core;
using GexoClipboard.Store;
using Xunit;

namespace GexoClipboard.Store.Tests;

public class ItemStoreTests
{
    [Fact]
    public void InsertReadBackAndOrder()
    {
        using var temp = new TempStore();
        long first = Items.Insert(temp.Store, Items.Text("first entry"), 1_000);
        long second = Items.Insert(temp.Store, Items.Text("second entry"), 2_000);

        var recent = temp.Store.Recent(10);
        Assert.Equal(2, recent.Count);
        Assert.Equal(second, recent[0].Id);   // newest first
        Assert.Equal(first, recent[1].Id);
        Assert.Equal("first entry", temp.Store.Get(first)!.Body);
    }

    [Fact]
    public void SameContentTwiceIsOneRowMovedToTheTop()
    {
        using var temp = new TempStore();
        long id = Items.Insert(temp.Store, Items.Text("repeated line"), 1_000);
        Items.Insert(temp.Store, Items.Text("other"), 2_000);
        var again = temp.Store.Insert(Items.Text("repeated line"), ItemHasher.Hash(Items.Text("repeated line")), 3_000);

        Assert.Equal(DuplicateAction.Touch, again.Action);
        Assert.Equal(id, again.Id);
        Assert.Equal(2, temp.Store.Count());
        Assert.Equal(id, temp.Store.Recent(10)[0].Id);
    }

    [Fact]
    public void SearchFindsTextWithPrefixAndArabic()
    {
        using var temp = new TempStore();
        Items.Insert(temp.Store, Items.Text("Meeting notes for the quarter"), 1_000);
        Items.Insert(temp.Store, Items.Text("مرحبا بالعالم"), 2_000);
        Items.Insert(temp.Store, Items.Text("unrelated line"), 3_000);

        Assert.Single(temp.Store.Search("meet", 10));
        Assert.Single(temp.Store.Search("Meeting", 10));
        Assert.Single(temp.Store.Search("مرحبا", 10));
        Assert.Empty(temp.Store.Search("absent", 10));
    }

    [Fact]
    public void TwoCharacterQueryUsesTheSubstringFallback()
    {
        using var temp = new TempStore();
        Items.Insert(temp.Store, Items.Text("alphabet"), 1_000);
        // "ph" is inside the word, which FTS5 cannot find but the fallback can.
        Assert.Single(temp.Store.Search("ph", 10));
    }

    [Fact]
    public void FiltersAndPinning()
    {
        using var temp = new TempStore();
        long textId = Items.Insert(temp.Store, Items.Text("text one", "notepad.exe"), 1_000);
        long imageId = Items.Insert(temp.Store, Items.Image(new byte[] { 1, 2, 3, 4 }, new byte[] { 9, 9 }), 2_000);

        Assert.Single(temp.Store.Recent(10, new ItemFilter(ImagesOnly: true)));
        Assert.Single(temp.Store.Recent(10, new ItemFilter(TextOnly: true)));
        Assert.Single(temp.Store.Recent(10, new ItemFilter(SourceExe: "notepad.exe")));

        Assert.True(temp.Store.SetPinned(textId, true));
        Assert.Equal(textId, temp.Store.Recent(10)[0].Id);   // pinned first despite being older
        Assert.Single(temp.Store.Recent(10, new ItemFilter(PinnedOnly: true)));
        Assert.True(temp.Store.Get(imageId)!.Kind == ItemKind.Image);
    }

    [Fact]
    public void ImageGoesToDiskAndDeleteRemovesRowAndFile()
    {
        using var temp = new TempStore();
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4, 5 };
        long id = Items.Insert(temp.Store, Items.Image(png, new byte[] { 7, 7, 7 }), 1_000);

        var record = temp.Store.Get(id)!;
        Assert.Equal("png", record.ImageFormat);
        Assert.NotNull(record.ImagePath);
        Assert.True(File.Exists(temp.Store.Images.FullPath(record.ImagePath!)));
        Assert.Single(temp.ImageFiles());

        Assert.True(temp.Store.Delete(id));
        Assert.Null(temp.Store.Get(id));
        Assert.Empty(temp.ImageFiles());
    }

    [Fact]
    public void SameImageTwiceWritesOneFile()
    {
        using var temp = new TempStore();
        var png = new byte[] { 1, 2, 3, 4, 5, 6 };
        Items.Insert(temp.Store, Items.Image(png, new byte[] { 1 }), 1_000);
        Items.Insert(temp.Store, Items.Image(png, new byte[] { 1 }), 5_000);

        Assert.Equal(1, temp.Store.Count());
        Assert.Single(temp.ImageFiles());
    }

    [Fact]
    public void OrphanSweepRemovesFilesWithNoRow()
    {
        using var temp = new TempStore();
        Items.Insert(temp.Store, Items.Image(new byte[] { 1, 2, 3 }, new byte[] { 1 }), 1_000);

        // A file that lost its row to a crash, and a temporary file from one.
        var orphan = temp.Store.Images.Write(new byte[] { 9, 9, 9, 9 }, "png", new byte[] { 4, 5, 6 });
        var tempFile = temp.Store.Images.FullPath(orphan) + ".tmp";
        File.WriteAllBytes(tempFile, new byte[] { 1 });

        int removed = temp.Store.SweepOrphans();
        Assert.Equal(2, removed);
        Assert.Single(temp.ImageFiles());
    }

    [Fact]
    public void ClearAllEmptiesRowsAndFiles()
    {
        using var temp = new TempStore();
        Items.Insert(temp.Store, Items.Text("one"), 1_000);
        Items.Insert(temp.Store, Items.Image(new byte[] { 1, 2 }, new byte[] { 3 }), 2_000);

        int removed = temp.Store.ClearAll();
        Assert.Equal(2, removed);
        Assert.Equal(0, temp.Store.Count());
        Assert.Empty(temp.ImageFiles());
    }

    [Fact]
    public void StatsCountKindsAndSizes()
    {
        using var temp = new TempStore();
        Items.Insert(temp.Store, Items.Text("hello"), 1_000);
        Items.Insert(temp.Store, Items.Image(new byte[] { 1, 2, 3, 4 }, new byte[] { 5 }), 2_000);

        var stats = temp.Store.Stats();
        Assert.Equal(2, stats.Items);
        Assert.Equal(1, stats.TextItems);
        Assert.Equal(1, stats.ImageItems);
        Assert.Equal(1, stats.ImageFiles);
        Assert.True(stats.ImageBytes > 0);
        Assert.True(stats.DatabaseBytes > 0);
    }

    [Fact]
    public void ReopeningKeepsEverythingAndDoesNotRemigrate()
    {
        using var temp = new TempStore();
        Items.Insert(temp.Store, Items.Text("persisted"), 1_000);
        temp.Store.Dispose();

        using var reopened = new ItemStore(temp.Paths);
        int from = reopened.Initialize();
        Assert.Equal(Schema.Version, from);
        Assert.Equal(1, reopened.Count());
        Assert.Equal("persisted", reopened.Recent(1)[0].Body);
    }

    [Fact]
    public void FileListAndHtmlSurviveTheRoundTrip()
    {
        using var temp = new TempStore();
        var files = new CapturedItem { Kind = ItemKind.Files, Preview = "C:\\a.txt (+1 more)" };
        files.Files.AddRange(new[] { "C:\\a.txt", "C:\\b.txt" });
        long filesId = Items.Insert(temp.Store, files, 1_000);

        var html = new CapturedItem
        {
            Kind = ItemKind.Html,
            Body = "bold text",
            RawHtml = HtmlFormat.Build("<b>bold text</b>"),
            Preview = "bold text",
        };
        long htmlId = Items.Insert(temp.Store, html, 2_000);

        var filesRow = temp.Store.Get(filesId)!;
        Assert.Equal(ItemKind.Files, filesRow.Kind);
        Assert.Equal(new[] { "C:\\a.txt", "C:\\b.txt" }, filesRow.Files);

        var htmlRow = temp.Store.Get(htmlId)!;
        Assert.Equal(ItemKind.Html, htmlRow.Kind);
        Assert.Contains("<b>bold text</b>", htmlRow.RawHtml);
        Assert.Single(temp.Store.Search("bold", 10));
    }
}
