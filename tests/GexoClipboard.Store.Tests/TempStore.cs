using GexoClipboard.Core;
using GexoClipboard.Store;
using Xunit;

[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]

namespace GexoClipboard.Store.Tests;

/// <summary>A store in a throwaway folder, deleted when the test ends.</summary>
public sealed class TempStore : IDisposable
{
    public TempStore()
    {
        Root = Path.Combine(Path.GetTempPath(), "gexoclipboard-tests", Guid.NewGuid().ToString("n"));
        Paths = new StorePaths(Root);
        Store = new ItemStore(Paths);
        Store.Initialize();
    }

    public string Root { get; }
    public StorePaths Paths { get; }
    public ItemStore Store { get; }

    public string[] ImageFiles() =>
        Directory.Exists(Paths.ImagesPath)
            ? Directory.GetFiles(Paths.ImagesPath, "*", SearchOption.AllDirectories)
            : Array.Empty<string>();

    public void Dispose()
    {
        Store.Dispose();
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
            // A leaked file handle must not fail the test that already passed.
        }
    }
}

internal static class Items
{
    public static CapturedItem Text(string body, string exe = "notepad.exe", long? createdMs = null)
    {
        var item = new CapturedItem
        {
            Kind = ItemKind.Text,
            Body = body,
            Preview = Preview.Build(ItemKind.Text, body),
            SourceExe = exe,
        };
        ItemCaps.Apply(item);
        return item;
    }

    public static CapturedItem Image(byte[] png, byte[] thumb, string exe = "mspaint.exe")
    {
        var item = new CapturedItem
        {
            Kind = ItemKind.Image,
            ImagePng = png,
            Thumb = thumb,
            ImageWidth = 1920,
            ImageHeight = 1080,
            Preview = string.Empty,
            SourceExe = exe,
        };
        ItemCaps.Apply(item);
        return item;
    }

    public static long Insert(ItemStore store, CapturedItem item, long nowMs)
    {
        var hash = ItemHasher.Hash(item);
        return store.Insert(item, hash, nowMs).Id;
    }
}
