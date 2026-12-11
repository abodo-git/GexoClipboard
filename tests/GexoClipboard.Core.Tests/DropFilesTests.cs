using System.Buffers.Binary;
using System.Text;
using GexoClipboard.Core;
using Xunit;

namespace GexoClipboard.Core.Tests;

public class DropFilesTests
{
    /// <summary>
    /// Builds a DROPFILES buffer the way Explorer does: a 20-byte header with
    /// fWide, then a double-null-terminated UTF-16 list.
    /// </summary>
    private static byte[] Build(IEnumerable<string> paths, bool wide = true)
    {
        using var stream = new MemoryStream();
        var header = new byte[20];
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(0), 20);  // pFiles
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(16), wide ? 1u : 0u);
        stream.Write(header);

        foreach (var path in paths)
        {
            if (wide)
            {
                var bytes = Encoding.Unicode.GetBytes(path);
                stream.Write(bytes);
                stream.Write(new byte[2]);
            }
            else
            {
                stream.Write(Encoding.Latin1.GetBytes(path));
                stream.WriteByte(0);
            }
        }
        stream.Write(wide ? new byte[2] : new byte[1]);
        return stream.ToArray();
    }

    [Fact]
    public void OnePath()
    {
        var buffer = Build(new[] { "C:\\Users\\abdalla\\report.docx" });
        var result = DropFiles.Parse(buffer);
        Assert.True(result.Ok);
        Assert.True(result.Wide);
        Assert.Single(result.Paths);
        Assert.Equal("C:\\Users\\abdalla\\report.docx", result.Paths[0]);
    }

    [Fact]
    public void ThreePathsKeepTheirOrder()
    {
        var buffer = Build(new[]
        {
            "C:\\a.txt",
            "D:\\folder with spaces\\b.png",
            "\\\\server\\share\\c.pdf",
        });
        var result = DropFiles.Parse(buffer);
        Assert.True(result.Ok);
        Assert.Equal(3, result.Paths.Count);
        Assert.Equal("D:\\folder with spaces\\b.png", result.Paths[1]);
        Assert.Equal("\\\\server\\share\\c.pdf", result.Paths[2]);
    }

    [Fact]
    public void ArabicPathSurvives()
    {
        const string arabic = "C:\\مرحبا.txt";
        var result = DropFiles.Parse(Build(new[] { arabic }));
        Assert.True(result.Ok);
        Assert.Equal(arabic, result.Paths[0]);
    }

    [Fact]
    public void NarrowListIsRead()
    {
        var result = DropFiles.Parse(Build(new[] { "C:\\narrow.txt" }, wide: false));
        Assert.True(result.Ok);
        Assert.False(result.Wide);
        Assert.Equal("C:\\narrow.txt", result.Paths[0]);
    }

    [Fact]
    public void CapAtMaxPaths()
    {
        var many = Enumerable.Range(0, 12).Select(i => $"C:\\f{i}.txt");
        var result = DropFiles.Parse(Build(many), maxPaths: 5);
        Assert.True(result.Ok);
        Assert.Equal(5, result.Paths.Count);
        Assert.True(result.Truncated);
    }

    [Fact]
    public void BadInputIsRefusedNotCrashed()
    {
        Assert.False(DropFiles.Parse(new byte[] { 1, 0, 0, 0 }).Ok);
        Assert.False(DropFiles.Parse(Array.Empty<byte>()).Ok);

        var badOffset = Build(new[] { "C:\\a.txt" });
        badOffset[0] = 0xFF;  // pFiles now points far outside the buffer
        var result = DropFiles.Parse(badOffset);
        Assert.False(result.Ok);
        Assert.NotNull(result.Error);
    }

    [Fact]
    public void EmptyListIsRefused()
    {
        Assert.False(DropFiles.Parse(Build(Array.Empty<string>())).Ok);
    }

    [Fact]
    public void SinglePathWithNoTerminatingDoubleNullIsStillRead()
    {
        // Some programs forget the final null. The last path is still complete
        // because its own terminator is there.
        var buffer = Build(new[] { "C:\\last.txt" });
        var trimmed = buffer[..^2];
        var result = DropFiles.Parse(trimmed);
        Assert.True(result.Ok);
        Assert.Equal("C:\\last.txt", result.Paths[0]);
    }
}
