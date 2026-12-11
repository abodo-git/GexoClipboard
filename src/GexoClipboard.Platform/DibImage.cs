using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GexoClipboard.Core;

namespace GexoClipboard.Platform;

/// <summary>
/// Bitmaps on the clipboard. A <c>CF_DIB</c> is a <c>BITMAPINFOHEADER</c> followed by
/// pixel rows that run bottom-up; a PNG is a PNG. Storing and pasting happen in PNG,
/// so this is where the two meet (section 11).
/// </summary>
public static class DibImage
{
    public const int BitmapInfoHeaderSize = 40;
    public const int BitmapCoreHeaderSize = 12;

    public sealed record Encoded(byte[] Png, int Width, int Height, byte[] Thumbnail);

    public readonly record struct Header(
        int Width,
        int Height,
        int BitCount,
        int HeaderSize,
        int PaletteBytes,
        int Compression,
        bool TopDown)
    {
        public int PixelOffset => HeaderSize + PaletteBytes;

        public int Stride => ((Width * BitCount + 31) / 32) * 4;

        public bool Usable => Width > 0 && Height > 0 && (BitCount == 24 || BitCount == 32) && Compression == 0;
    }

    /// <summary>Reads the DIB header. Returns a header with <see cref="Header.Usable"/> false for anything unsupported.</summary>
    public static Header ReadHeader(ReadOnlySpan<byte> dib)
    {
        if (dib.Length < BitmapCoreHeaderSize) return default;

        int headerSize = BitConverter.ToInt32(dib[..4]);
        if (headerSize == BitmapCoreHeaderSize)
        {
            int width = BitConverter.ToInt16(dib[4..6]);
            int height = BitConverter.ToInt16(dib[6..8]);
            int bitCount = BitConverter.ToInt16(dib[10..12]);
            int palette = bitCount <= 8 ? (1 << bitCount) * 3 : 0;
            return new Header(width, Math.Abs(height), bitCount, headerSize, palette, 0, height < 0);
        }

        if (dib.Length < BitmapInfoHeaderSize) return default;
        int w = BitConverter.ToInt32(dib[4..8]);
        int h = BitConverter.ToInt32(dib[8..12]);
        int bits = BitConverter.ToInt16(dib[14..16]);
        int compression = BitConverter.ToInt32(dib[16..20]);
        int coloursUsed = BitConverter.ToInt32(dib[32..36]);
        int paletteBytes = bits <= 8 ? (coloursUsed > 0 ? coloursUsed : 1 << bits) * 4 : 0;
        return new Header(w, Math.Abs(h), bits, headerSize, paletteBytes, compression, h < 0);
    }

    /// <summary>
    /// Decodes a DIB, re-encodes it as PNG, and builds the 256 px thumbnail the palette
    /// draws. Returns null for a format this does not handle, or for a picture over the
    /// pixel cap, rather than throwing on the capture thread.
    /// </summary>
    public static Encoded? TryEncode(byte[] dib, long maxPixels = CaptureLimits.MaxImagePixels, int thumbSide = 256)
    {
        if (dib is null || dib.Length == 0) return null;
        var header = ReadHeader(dib);
        if (!header.Usable) return null;
        if ((long)header.Width * header.Height > maxPixels) return null;
        if (dib.Length < header.PixelOffset + header.Stride * header.Height) return null;

        int width = header.Width;
        int height = header.Height;
        int sourceStride = header.Stride;
        int bytesPerPixel = header.BitCount / 8;
        var bgra = new byte[width * height * 4];

        for (int y = 0; y < height; y++)
        {
            int sourceRow = header.TopDown ? y : height - 1 - y;
            int sourceBase = header.PixelOffset + sourceRow * sourceStride;
            int targetBase = y * width * 4;
            for (int x = 0; x < width; x++)
            {
                int s = sourceBase + x * bytesPerPixel;
                int t = targetBase + x * 4;
                bgra[t] = dib[s];
                bgra[t + 1] = dib[s + 1];
                bgra[t + 2] = dib[s + 2];
                bgra[t + 3] = bytesPerPixel == 4 ? dib[s + 3] : (byte)255;
            }
        }

        var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, bgra, width * 4);
        source.Freeze();
        return new Encoded(EncodePng(source), width, height, Thumbnail(source, thumbSide));
    }

    /// <summary>Reads a PNG and prepares it for storage, with its thumbnail.</summary>
    public static Encoded? FromPng(byte[] png, int thumbSide = 256)
    {
        if (png is null || png.Length == 0) return null;
        try
        {
            var frame = BitmapFrame.Create(new MemoryStream(png), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            frame.Freeze();
            BitmapSource source = frame.Format == PixelFormats.Bgra32
                ? frame
                : new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
            if (source.CanFreeze) source.Freeze();
            return new Encoded(png, source.PixelWidth, source.PixelHeight, Thumbnail(source, thumbSide));
        }
        catch (Exception error) when (error is NotSupportedException or ArgumentException or FileFormatException or IOException)
        {
            return null;
        }
    }

    /// <summary>Builds a bottom-up 32-bit DIB, which is what most targets want.</summary>
    public static byte[] ToDib(Encoded encoded)
    {
        var frame = BitmapFrame.Create(new MemoryStream(encoded.Png), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        frame.Freeze();
        var source = frame.Format == PixelFormats.Bgra32
            ? (BitmapSource)frame
            : new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        if (source.CanFreeze) source.Freeze();

        int width = source.PixelWidth;
        int height = source.PixelHeight;
        int stride = width * 4;
        var pixels = new byte[stride * height];
        source.CopyPixels(pixels, stride, 0);

        var dib = new byte[BitmapInfoHeaderSize + pixels.Length];
        BitConverter.GetBytes(BitmapInfoHeaderSize).CopyTo(dib, 0);
        BitConverter.GetBytes(width).CopyTo(dib, 4);
        BitConverter.GetBytes(height).CopyTo(dib, 8);      // positive: rows run bottom-up
        BitConverter.GetBytes((short)1).CopyTo(dib, 12);   // planes
        BitConverter.GetBytes((short)32).CopyTo(dib, 14);  // bit count
        BitConverter.GetBytes(pixels.Length).CopyTo(dib, 20);

        for (int y = 0; y < height; y++)
        {
            int sourceRow = (height - 1 - y) * stride;
            Buffer.BlockCopy(pixels, sourceRow, dib, BitmapInfoHeaderSize + y * stride, stride);
        }
        return dib;
    }

    private static byte[] EncodePng(BitmapSource source)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static byte[] Thumbnail(BitmapSource source, int maxSide)
    {
        double scale = Math.Min(1.0, (double)maxSide / Math.Max(source.PixelWidth, source.PixelHeight));
        BitmapSource scaled = scale >= 1.0
            ? source
            : new TransformedBitmap(source, new ScaleTransform(scale, scale));
        if (scaled.CanFreeze) scaled.Freeze();
        return EncodePng(scaled);
    }
}
