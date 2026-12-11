using System.IO;
using System.Linq;
using GexoClipboard.Platform;
using Xunit;

namespace GexoClipboard.Platform.Tests;

/// <summary>
/// What can be tested without a clipboard: the DIB header arithmetic and the
/// conversion round trip, and the process-name normalisation the ignore list depends
/// on. Anything that needs a real clipboard lives in the probe and is run on a
/// desktop; these tests do not pretend to cover it.
/// </summary>
public class DibImageTests
{
    /// <summary>A 2x2 bottom-up 24-bit DIB: two rows of two pixels, padded to 4 bytes.</summary>
    private static byte[] BuildDib24(int width, int height, byte fill)
    {
        int stride = ((width * 3 + 3) / 4) * 4;
        var dib = new byte[40 + stride * height];
        BitConverter.GetBytes(40).CopyTo(dib, 0);
        BitConverter.GetBytes(width).CopyTo(dib, 4);
        BitConverter.GetBytes(height).CopyTo(dib, 8);
        BitConverter.GetBytes((short)1).CopyTo(dib, 12);
        BitConverter.GetBytes((short)24).CopyTo(dib, 14);
        BitConverter.GetBytes(0).CopyTo(dib, 16);   // BI_RGB
        BitConverter.GetBytes(stride * height).CopyTo(dib, 20);
        for (int i = 40; i < dib.Length; i++) dib[i] = fill;
        return dib;
    }

    [Fact]
    public void HeaderIsReadFromABitmapInfoHeader()
    {
        var header = DibImage.ReadHeader(BuildDib24(2, 2, 0x40));
        Assert.True(header.Usable);
        Assert.Equal(2, header.Width);
        Assert.Equal(2, header.Height);
        Assert.Equal(24, header.BitCount);
        Assert.Equal(40, header.HeaderSize);
        Assert.Equal(40, header.PixelOffset);
        Assert.Equal(8, header.Stride);   // two pixels of three bytes, padded to four
    }

    [Fact]
    public void CoreHeaderIsReadToo()
    {
        var dib = new byte[12 + 4];
        BitConverter.GetBytes(12).CopyTo(dib, 0);
        BitConverter.GetBytes((short)1).CopyTo(dib, 4);
        BitConverter.GetBytes((short)1).CopyTo(dib, 6);
        BitConverter.GetBytes((short)24).CopyTo(dib, 10);

        var header = DibImage.ReadHeader(dib);
        Assert.Equal(1, header.Width);
        Assert.Equal(1, header.Height);
        Assert.Equal(24, header.BitCount);
        Assert.Equal(12, header.HeaderSize);
    }

    [Fact]
    public void EncodingProducesAPngAndAThumbnail()
    {
        var encoded = DibImage.TryEncode(BuildDib24(8, 8, 0x7F));
        Assert.NotNull(encoded);
        Assert.Equal(8, encoded!.Width);
        Assert.Equal(8, encoded.Height);
        Assert.True(encoded.Png.Length > 8);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, encoded.Png[..4]);
        Assert.True(encoded.Thumbnail.Length > 8);
    }

    [Fact]
    public void UnsupportedBitDepthIsRefusedRatherThanThrowing()
    {
        var dib = BuildDib24(2, 2, 1);
        BitConverter.GetBytes((short)16).CopyTo(dib, 14);
        Assert.Null(DibImage.TryEncode(dib));
    }

    [Fact]
    public void OversizedPictureIsRefused()
    {
        var dib = BuildDib24(4, 4, 1);
        BitConverter.GetBytes(100000).CopyTo(dib, 4);   // claims 100,000 pixels wide
        Assert.Null(DibImage.TryEncode(dib));
    }

    [Fact]
    public void ShortBufferIsRefused()
    {
        var dib = BuildDib24(8, 8, 1);
        var truncated = dib[..60];
        Assert.Null(DibImage.TryEncode(truncated));
    }

    [Fact]
    public void PngToDibRoundTripKeepsTheSize()
    {
        var encoded = DibImage.TryEncode(BuildDib24(4, 3, 0x22));
        Assert.NotNull(encoded);

        var dib = DibImage.ToDib(encoded!);
        var header = DibImage.ReadHeader(dib);
        Assert.Equal(4, header.Width);
        Assert.Equal(3, header.Height);
        Assert.Equal(32, header.BitCount);
        Assert.Equal(40, header.HeaderSize);
        Assert.False(header.TopDown);
        Assert.Equal(40 + 4 * 4 * 3, dib.Length);
    }

    [Fact]
    public void ANonPngIsRefused()
    {
        Assert.Null(DibImage.FromPng(new byte[] { 1, 2, 3, 4, 5 }));
    }
}

public class ProcessNamesTests
{
    [Theory]
    [InlineData("C:\\Program Files\\KeePass Password Safe\\KeePass.exe", "keepass.exe")]
    [InlineData("C:/Tools/vault.exe", "vault.exe")]
    [InlineData("mstsc.exe", "mstsc.exe")]
    [InlineData("", "")]
    public void ExecutableNamesAreLowercasedAndStripped(string path, string expected)
    {
        Assert.Equal(expected, ProcessNames.Normalize(path));
    }

    [Fact]
    public void TheIgnoreListMatchesTheNormalisedName()
    {
        string exe = ProcessNames.Normalize("C:\\Program Files\\KeePass Password Safe\\KeePass.exe");
        Assert.True(GexoClipboard.Core.IgnoreList.Matches(new[] { "keepass.exe" }, exe, string.Empty));
    }
}
