using System.Text;
using GexoClipboard.Core;
using Xunit;

namespace GexoClipboard.Core.Tests;

public class HtmlFormatTests
{
    [Fact]
    public void RoundTripThroughBuildAndParse()
    {
        const string fragment = "<b>Hello</b> world";
        var buffer = Encoding.UTF8.GetBytes(HtmlFormat.Build(fragment, "https://example.com/a"));

        var header = HtmlFormat.Parse(buffer);
        Assert.True(header.Ok);
        Assert.Equal("https://example.com/a", header.SourceUrl);
        Assert.True(header.StartFragment > header.StartHtml);
        Assert.True(header.EndFragment < header.EndHtml);
        Assert.True(header.EndHtml <= buffer.Length);

        var extracted = HtmlFormat.Extract(buffer);
        Assert.True(extracted.Ok);
        Assert.Equal(fragment, extracted.Html);
        Assert.Equal("Hello world", extracted.PlainText);
    }

    [Fact]
    public void OffsetsSurviveMultiByteContentBeforeTheFragment()
    {
        // A source URL with non-ASCII bytes shifts every offset; the parser must
        // work in bytes, not characters.
        const string fragment = "مرحبا GexoClipboard";
        var buffer = Encoding.UTF8.GetBytes(HtmlFormat.Build(fragment, "https://example.com/مر"));
        var extracted = HtmlFormat.Extract(buffer);
        Assert.True(extracted.Ok);
        Assert.Equal(fragment, extracted.Html);
    }

    [Fact]
    public void HeaderWithoutSourceUrl()
    {
        var buffer = Encoding.UTF8.GetBytes(HtmlFormat.Build("<i>only</i>"));
        var header = HtmlFormat.Parse(buffer);
        Assert.True(header.Ok);
        Assert.Equal(string.Empty, header.SourceUrl);
        Assert.Equal("<i>only</i>", HtmlFormat.Extract(buffer).Html);
    }

    [Fact]
    public void WordStyleHeaderWithoutFragmentMarkers()
    {
        // Word and some editors give a document with StartHTML/EndHTML but no
        // fragment offsets. The whole document is the item then.
        const string document = "<html><body><p>pasted from Word</p></body></html>";
        const int startHtml = 200;
        int endHtml = startHtml + document.Length;
        var header = "Version:0.9\r\n"
                     + $"StartHTML:{startHtml:D10}\r\n"
                     + $"EndHTML:{endHtml:D10}\r\n"
                     + $"StartFragment:{0:D10}\r\n"
                     + $"EndFragment:{0:D10}\r\n";
        var buffer = Encoding.UTF8.GetBytes(header.PadRight(startHtml) + document);

        var extracted = HtmlFormat.Extract(buffer);
        Assert.True(extracted.Ok);
        Assert.Equal(document, extracted.Html);
        Assert.Equal("pasted from Word", extracted.PlainText);
    }

    [Fact]
    public void PlainTextStripsTagsDecodesEntitiesAndDropsScripts()
    {
        const string html =
            "<style>p{color:red}</style><p>a &amp; b &lt;c&gt; &quot;d&quot; &#39;e&#39; "
            + "&#x41;</p><script>alert(1)</script><div>tail&nbsp;end</div>";
        Assert.Equal("a & b <c> \"d\" 'e' A tail end", HtmlFormat.ToPlainText(html));
    }

    [Fact]
    public void WhitespaceCollapsesAndEndsAreTrimmed()
    {
        Assert.Equal("one two", HtmlFormat.ToPlainText("  <p>one</p>\n\n   <p>two</p>  "));
        Assert.Equal(string.Empty, HtmlFormat.ToPlainText(""));
        Assert.Equal(string.Empty, HtmlFormat.ToPlainText(null));
    }

    [Fact]
    public void BrokenBuffersAreRefused()
    {
        Assert.False(HtmlFormat.Parse(Array.Empty<byte>()).Ok);
        Assert.False(HtmlFormat.Parse(Encoding.ASCII.GetBytes("<html><body>no header</body></html>")).Ok);

        var badOffsets = Encoding.ASCII.GetBytes(
            "Version:0.9\r\nStartHTML:0000000100\r\nEndHTML:0000000200\r\n"
            + "StartFragment:0000000900\r\nEndFragment:0000000950\r\n"
            + new string(' ', 100));
        Assert.False(HtmlFormat.Parse(badOffsets).Ok);
        Assert.False(HtmlFormat.Extract(badOffsets).Ok);

        var notANumber = Encoding.ASCII.GetBytes(
            "Version:0.9\r\nStartHTML:abcdef\r\nEndHTML:0000000200\r\n");
        Assert.False(HtmlFormat.Parse(notANumber).Ok);
    }

    [Fact]
    public void InvertedFragmentOffsetsAreRefused()
    {
        var buffer = Encoding.UTF8.GetBytes(HtmlFormat.Build("<b>x</b>"));
        var text = Encoding.UTF8.GetString(buffer);
        int at = text.IndexOf("StartFragment:", StringComparison.Ordinal) + "StartFragment:".Length;
        var patched = text[..at] + "9999999999" + text[(at + 10)..];
        Assert.False(HtmlFormat.Extract(Encoding.UTF8.GetBytes(patched)).Ok);
    }

    [Fact]
    public void UnterminatedTagDoesNotHang()
    {
        Assert.Equal("safe", HtmlFormat.ToPlainText("safe<unterminated"));
    }
}

public class CapturedItemTests
{
    [Fact]
    public void KindNamesRoundTrip()
    {
        foreach (var kind in Enum.GetValues<ItemKind>())
        {
            Assert.True(ItemKinds.TryParse(ItemKinds.Name(kind), out var parsed));
            Assert.Equal(kind, parsed);
        }
        Assert.False(ItemKinds.TryParse("nonsense", out _));
    }

    [Fact]
    public void TextOverTheCapIsCutOnACharacterBoundary()
    {
        var item = new CapturedItem
        {
            Kind = ItemKind.Text,
            // Two-byte characters, so a byte cut would split one.
            Body = string.Concat(Enumerable.Repeat("م", CaptureLimits.MaxTextBytes)),
        };
        long original = Encoding.UTF8.GetByteCount(item.Body);

        Assert.True(ItemCaps.Apply(item));
        Assert.True(item.Truncated);
        Assert.True(Encoding.UTF8.GetByteCount(item.Body) <= CaptureLimits.MaxTextBytes);
        Assert.Equal(original, item.SizeBytes);
        Assert.DoesNotContain('\uFFFD', item.Body);
    }

    [Fact]
    public void TextUnderTheCapIsUntouched()
    {
        var item = new CapturedItem { Kind = ItemKind.Text, Body = "short" };
        Assert.False(ItemCaps.Apply(item));
        Assert.False(item.Truncated);
        Assert.Equal("short", item.Body);
        Assert.Equal(5, item.SizeBytes);
    }

    [Fact]
    public void FileListsAreCapped()
    {
        var item = new CapturedItem { Kind = ItemKind.Files };
        for (int i = 0; i < 1200; i++) item.Files.Add($"C:\\f{i}");

        Assert.True(ItemCaps.Apply(item));
        Assert.Equal(CaptureLimits.MaxPaths, item.Files.Count);
        Assert.True(item.Truncated);
    }

    [Fact]
    public void PreviewCollapsesWhitespaceAndCutsAt500()
    {
        Assert.Equal("one two three", Preview.Build(ItemKind.Text, "one\n\ntwo\t three  "));
        Assert.Equal(CaptureLimits.PreviewChars, Preview.Build(ItemKind.Text, new string('a', 2000)).Length);
        Assert.Equal("C:\\a.txt", Preview.Build(ItemKind.Files, "", new[] { "C:\\a.txt" }));
        Assert.Equal("C:\\a.txt (+1 more)", Preview.Build(ItemKind.Files, "", new[] { "C:\\a.txt", "C:\\b.txt" }));
        Assert.Equal(string.Empty, Preview.Build(ItemKind.Files, "", Array.Empty<string>()));
    }

    [Fact]
    public void PreviewKeepsArabicIntactAtTheCut()
    {
        var preview = Preview.Build(ItemKind.Text, string.Concat(Enumerable.Repeat("م", 600)));
        Assert.Equal(CaptureLimits.PreviewChars, preview.Length);
        Assert.DoesNotContain('\uFFFD', preview);
    }

    [Fact]
    public void HashIsStableKindSensitiveAndContentSensitive()
    {
        var a = new CapturedItem { Kind = ItemKind.Text, Body = "hello" };
        var b = new CapturedItem { Kind = ItemKind.Text, Body = "hello" };
        Assert.Equal(ItemHasher.Hash(a), ItemHasher.Hash(b));

        var otherKind = new CapturedItem { Kind = ItemKind.Url, Body = "hello" };
        Assert.NotEqual(ItemHasher.Hash(a), ItemHasher.Hash(otherKind));

        var trailing = new CapturedItem { Kind = ItemKind.Text, Body = "hello " };
        Assert.NotEqual(ItemHasher.Hash(a), ItemHasher.Hash(trailing));
    }

    [Fact]
    public void FileHashCoversTheWholeListInOrder()
    {
        var a = new CapturedItem { Kind = ItemKind.Files };
        a.Files.AddRange(new[] { "C:\\a.txt", "C:\\b.txt" });
        var b = new CapturedItem { Kind = ItemKind.Files };
        b.Files.AddRange(new[] { "C:\\a.txt", "C:\\b.txt" });
        Assert.Equal(ItemHasher.Hash(a), ItemHasher.Hash(b));

        var reordered = new CapturedItem { Kind = ItemKind.Files };
        reordered.Files.AddRange(new[] { "C:\\b.txt", "C:\\a.txt" });
        Assert.NotEqual(ItemHasher.Hash(a), ItemHasher.Hash(reordered));
    }

    [Fact]
    public void ImageHashIsTheHashOfThePng()
    {
        // The same picture twice is one row and one file on disk, so the hash has
        // to be the bytes that get written, not the DIB they came from.
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3 };
        var a = new CapturedItem { Kind = ItemKind.Image, ImagePng = png };
        var b = new CapturedItem { Kind = ItemKind.Image, ImagePng = (byte[])png.Clone() };
        Assert.Equal(ItemHasher.Hash(a), ItemHasher.Hash(b));
        Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(png)).ToLowerInvariant(),
            ItemHasher.ToHex(ItemHasher.Hash(a)));
    }

    [Fact]
    public void DuplicateDecision()
    {
        Assert.Equal(DuplicateAction.Insert, DuplicatePolicy.Decide(false, 10_000, 0));
        Assert.Equal(DuplicateAction.IgnoreBurst, DuplicatePolicy.Decide(true, 10_000, 9_000));
        Assert.Equal(DuplicateAction.Touch, DuplicatePolicy.Decide(true, 10_000, 6_000));
        Assert.Equal(DuplicateAction.Touch, DuplicatePolicy.Decide(true, 10_000, 7_000));
        Assert.Equal(DuplicateAction.Touch, DuplicatePolicy.Decide(true, 10_000, 0));
    }
}
