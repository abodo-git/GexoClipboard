using GexoClipboard.Core;
using GexoClipboard.Store;
using Xunit;

namespace GexoClipboard.Store.Tests;

public class CleanupTests
{
    [Fact]
    public void ByAgeDeletesOnlyWhatIsOlderThanTheCutoff()
    {
        using var temp = new TempStore();
        var ids = new List<long>();
        for (int i = 0; i < 5; i++) ids.Add(Items.Insert(temp.Store, Items.Text($"entry {i}"), 1_000 + i * 1_000));

        var engine = new CleanupEngine(temp.Store);
        var preview = engine.Preview(new CleanupRequest(CleanupMode.ByAge, OlderThanMs: 3_500));

        Assert.Equal(3, preview.Count);
        Assert.Equal(ids[0], preview.Oldest!.Id);
        Assert.Equal(ids[2], preview.Newest!.Id);
        Assert.True(preview.Bytes > 0);

        var result = engine.Apply(preview);
        Assert.Equal(3, result.Deleted);
        Assert.Equal(2, temp.Store.Count());
        Assert.Null(temp.Store.Get(ids[0]));
        Assert.NotNull(temp.Store.Get(ids[3]));
    }

    [Fact]
    public void PinnedEntriesAreNeverTouchedByAnyMode()
    {
        using var temp = new TempStore();
        long pinned = Items.Insert(temp.Store, Items.Text("keep me"), 1_000);
        long plain = Items.Insert(temp.Store, Items.Text("delete me"), 2_000);
        temp.Store.SetPinned(pinned, true);

        var engine = new CleanupEngine(temp.Store);

        var byAge = engine.Preview(new CleanupRequest(CleanupMode.ByAge, OlderThanMs: 9_000));
        Assert.Equal(1, byAge.Count);
        Assert.DoesNotContain(pinned, byAge.Ids);
        engine.Apply(byAge);

        var bySize = engine.Preview(new CleanupRequest(CleanupMode.ByTotalSize, TargetBytes: 0));
        Assert.Equal(0, bySize.Count);   // only the pinned row is left

        var byKind = engine.Preview(new CleanupRequest(CleanupMode.ByContentType, Kind: ItemKind.Text));
        Assert.Equal(0, byKind.Count);

        Assert.Equal(1, temp.Store.Count());
        Assert.NotNull(temp.Store.Get(pinned));
        Assert.Null(temp.Store.Get(plain));
    }

    [Fact]
    public void ByTotalSizeTakesTheOldestFirstUntilItReachesTheTarget()
    {
        using var temp = new TempStore();
        // Ten entries, roughly the same size each.
        var ids = new List<long>();
        for (int i = 0; i < 10; i++)
        {
            ids.Add(Items.Insert(temp.Store, Items.Text(new string('x', 1_000) + i), 1_000 + i * 1_000));
        }

        var engine = new CleanupEngine(temp.Store);
        var sizes = ids.Select(id => engine.BytesOf(temp.Store.Get(id)!)).ToList();
        long total = sizes.Sum();
        // Exactly the four oldest have to go for the store to fit.
        long target = total - sizes.Take(4).Sum();

        var preview = engine.Preview(new CleanupRequest(CleanupMode.ByTotalSize, TargetBytes: target));
        Assert.Equal(4, preview.Count);
        Assert.Equal(ids[0], preview.Oldest!.Id);
        Assert.Equal(ids[3], preview.Newest!.Id);

        engine.Apply(preview);
        Assert.Equal(6, temp.Store.Count());
        Assert.Null(temp.Store.Get(ids[0]));
        Assert.NotNull(temp.Store.Get(ids[4]));
    }

    [Fact]
    public void ByContentTypeTakesOnlyTheKindAsked()
    {
        using var temp = new TempStore();
        long image1 = Items.Insert(temp.Store, Items.Image(new byte[] { 1, 2, 3 }, new byte[] { 1 }), 1_000);
        long image2 = Items.Insert(temp.Store, Items.Image(new byte[] { 4, 5, 6 }, new byte[] { 2 }), 2_000);
        long text = Items.Insert(temp.Store, Items.Text("words stay"), 3_000);

        var engine = new CleanupEngine(temp.Store);
        var images = engine.Preview(new CleanupRequest(CleanupMode.ByContentType, Kind: ItemKind.Image));
        Assert.Equal(2, images.Count);
        Assert.True(images.ImageBytes > 0);
        engine.Apply(images);

        Assert.Equal(1, temp.Store.Count());
        Assert.Null(temp.Store.Get(image1));
        Assert.Null(temp.Store.Get(image2));
        Assert.NotNull(temp.Store.Get(text));
        Assert.Empty(temp.ImageFiles());   // the files went with the rows
    }

    [Fact]
    public void APreviewThatIsNotAppliedDeletesNothing()
    {
        using var temp = new TempStore();
        Items.Insert(temp.Store, Items.Text("one"), 1_000);
        Items.Insert(temp.Store, Items.Text("two"), 2_000);

        var engine = new CleanupEngine(temp.Store);
        var preview = engine.Preview(new CleanupRequest(CleanupMode.ByAge, OlderThanMs: 9_000));
        Assert.Equal(2, preview.Count);

        // He looked and cancelled: nothing was deleted.
        Assert.Equal(2, temp.Store.Count());
    }

    [Fact]
    public void AnEmptyPreviewDoesNothingAndSaysSo()
    {
        using var temp = new TempStore();
        Items.Insert(temp.Store, Items.Text("recent"), 5_000);

        var engine = new CleanupEngine(temp.Store);
        var preview = engine.Preview(new CleanupRequest(CleanupMode.ByAge, OlderThanMs: 1_000));
        Assert.True(preview.Empty);
        Assert.Equal(0, engine.Apply(preview).Deleted);
        Assert.Equal(1, temp.Store.Count());
    }

    [Fact]
    public void TheBytesFigureSplitsBetweenDatabaseAndImages()
    {
        using var temp = new TempStore();
        var png = new byte[4_000];
        new Random(7).NextBytes(png);
        Items.Insert(temp.Store, Items.Image(png, new byte[500]), 1_000);
        Items.Insert(temp.Store, Items.Text(new string('y', 2_000)), 2_000);

        var engine = new CleanupEngine(temp.Store);
        var preview = engine.Preview(new CleanupRequest(CleanupMode.ByAge, OlderThanMs: 9_000));

        Assert.Equal(2, preview.Count);
        Assert.True(preview.ImageBytes >= 4_000);
        Assert.True(preview.DatabaseBytes > 0);
        Assert.Equal(preview.Bytes, preview.ImageBytes + preview.DatabaseBytes);
    }
}
