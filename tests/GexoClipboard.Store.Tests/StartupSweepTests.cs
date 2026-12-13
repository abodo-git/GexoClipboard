using System.IO;
using GexoClipboard.Core;
using GexoClipboard.Store;
using Xunit;

namespace GexoClipboard.Store.Tests;

public class StartupSweepTests
{
    [Fact]
    public void CrashLeftoversNextToARealStoreAreRemoved()
    {
        using var temp = new TempStore();
        {
            var store = temp.Store;
            Items.Insert(store, Items.Text("a real entry"), 1_000);
            string orphan = Path.Combine(store.Paths.ImagesPath, "left", "behind.png");
            Directory.CreateDirectory(Path.GetDirectoryName(orphan)!);
            File.WriteAllBytes(orphan, new byte[] { 1, 2, 3 });

            var result = store.SweepOrphansAtStartup();

            Assert.False(result.Skipped);
            Assert.Equal(1, result.Deleted);
            Assert.False(File.Exists(orphan));
            Assert.Equal(1, store.Count());
        }
    }

    [Fact]
    public void AnEmptyDatabaseWithPicturesOnDiskIsLeftAlone()
    {
        // This is what a lost database looks like: no rows, and every picture in the folder with
        // nothing pointing at it. Deleting them would tidy away the only surviving copy.
        using var temp = new TempStore();
        {
            var store = temp.Store;
            string picture = Path.Combine(store.Paths.ImagesPath, "keep", "me.png");
            Directory.CreateDirectory(Path.GetDirectoryName(picture)!);
            File.WriteAllBytes(picture, new byte[] { 9, 9, 9 });

            var result = store.SweepOrphansAtStartup();

            Assert.True(result.Skipped);
            Assert.Equal(0, result.Deleted);
            Assert.Equal(1, result.ImageFilesOnDisk);
            Assert.True(File.Exists(picture));
        }
    }
}
