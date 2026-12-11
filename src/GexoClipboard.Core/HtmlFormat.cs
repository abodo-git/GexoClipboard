using System.Text;

namespace GexoClipboard.Core;

public sealed record HtmlFormatHeader(
    bool Ok,
    int StartHtml,
    int EndHtml,
    int StartFragment,
    int EndFragment,
    string SourceUrl,
    int HeaderLength,
    string? Error);

public sealed record HtmlFragmentResult(bool Ok, string Html, string PlainText, string? Error);

/// <summary>
/// The "HTML Format" clipboard format: an ASCII header followed by an HTML
/// document, with byte offsets into the whole buffer.
/// </summary>
/// <remarks>
/// <code>
/// Version:0.9
/// StartHTML:0000000105
/// EndHTML:0000000200
/// StartFragment:0000000140
/// EndFragment:0000000170
/// SourceURL:https://example.com/page
/// </code>
/// The fragment between StartFragment and EndFragment is the copied selection;
/// the rest of the document is page styling. Offsets are bytes, not characters,
/// so everything here works on the byte buffer and only decodes the slice it
/// needs.
/// </remarks>
public static class HtmlFormat
{
    public const string FormatName = "HTML Format";

    private const string Prefix = "<html><body>\r\n<!--StartFragment-->";
    private const string Suffix = "<!--EndFragment-->\r\n</body></html>";

    public static HtmlFormatHeader Parse(ReadOnlySpan<byte> buffer)
    {
        int pos = 0;
        int startHtml = -1, endHtml = -1, startFragment = -1, endFragment = -1;
        string sourceUrl = string.Empty;
        bool sawAny = false;

        while (pos < buffer.Length)
        {
            int newline = buffer[pos..].IndexOf((byte)'\n');
            if (newline < 0) break;
            newline += pos;
            var line = buffer[pos..newline];
            if (line.Length > 0 && line[^1] == (byte)'\r') line = line[..^1];
            if (line.Length == 0)
            {
                pos = newline + 1;
                break;
            }
            if (line[0] == (byte)'<') break;  // the document started without a blank line

            int colon = line.IndexOf((byte)':');
            if (colon < 0) break;

            string key = Encoding.ASCII.GetString(line[..colon]);
            string value = Encoding.ASCII.GetString(line[(colon + 1)..]).Trim();

            switch (key)
            {
                case "Version":
                    sawAny = true;
                    break;
                case "StartHTML":
                    sawAny = true;
                    if (!TryParseOffset(value, out startHtml))
                        return Fail("StartHTML is not a number");
                    break;
                case "EndHTML":
                    if (!TryParseOffset(value, out endHtml))
                        return Fail("EndHTML is not a number");
                    break;
                case "StartFragment":
                    if (!TryParseOffset(value, out startFragment))
                        return Fail("StartFragment is not a number");
                    break;
                case "EndFragment":
                    if (!TryParseOffset(value, out endFragment))
                        return Fail("EndFragment is not a number");
                    break;
                case "SourceURL":
                    sourceUrl = value;
                    break;
            }
            pos = newline + 1;
        }

        int headerLength = pos;
        if (!sawAny) return Fail("no HTML Format header", headerLength);

        if (startFragment >= 0 && endFragment > startFragment)
        {
            if (startFragment > buffer.Length || endFragment > buffer.Length)
                return Fail("fragment offsets outside the buffer", headerLength);
            return new HtmlFormatHeader(true, startHtml, endHtml, startFragment, endFragment,
                sourceUrl, headerLength, null);
        }

        if (startHtml >= 0 && endHtml > startHtml && endHtml <= buffer.Length)
        {
            // No fragment markers: the whole document is the item.
            return new HtmlFormatHeader(true, startHtml, endHtml, startFragment, endFragment,
                sourceUrl, headerLength, null);
        }

        return Fail("no usable offsets", headerLength);

        HtmlFormatHeader Fail(string error, int length = 0) =>
            new(false, startHtml, endHtml, startFragment, endFragment, sourceUrl, length, error);
    }

    public static HtmlFragmentResult Extract(ReadOnlySpan<byte> buffer)
    {
        var header = Parse(buffer);
        if (!header.Ok) return new HtmlFragmentResult(false, string.Empty, string.Empty, header.Error);

        int start = 0;
        int end = buffer.Length;
        if (header.StartFragment >= 0 && header.EndFragment > header.StartFragment)
        {
            start = header.StartFragment;
            end = header.EndFragment;
        }
        else if (header.StartHtml >= 0)
        {
            start = header.StartHtml;
            end = header.EndHtml;
        }

        if (start < 0 || end > buffer.Length || start > end)
        {
            return new HtmlFragmentResult(false, string.Empty, string.Empty, "fragment range invalid");
        }

        string html = Encoding.UTF8.GetString(buffer[start..end]);
        return new HtmlFragmentResult(true, html, ToPlainText(html), null);
    }

    /// <summary>
    /// Rebuilds a well-formed "HTML Format" buffer around a fragment, with byte
    /// offsets computed for this buffer. Needed when an item goes back to the
    /// clipboard: the offsets in the original copy point at the original document.
    /// </summary>
    public static string Build(string fragmentHtml, string? sourceUrl = null)
    {
        fragmentHtml ??= string.Empty;

        string MakeHeader(int startHtml, int endHtml, int startFragment, int endFragment)
        {
            var header = new StringBuilder(160);
            header.Append("Version:0.9\r\n");
            header.Append("StartHTML:").Append(startHtml.ToString("D10")).Append("\r\n");
            header.Append("EndHTML:").Append(endHtml.ToString("D10")).Append("\r\n");
            header.Append("StartFragment:").Append(startFragment.ToString("D10")).Append("\r\n");
            header.Append("EndFragment:").Append(endFragment.ToString("D10")).Append("\r\n");
            if (!string.IsNullOrEmpty(sourceUrl)) header.Append("SourceURL:").Append(sourceUrl).Append("\r\n");
            return header.ToString();
        }

        // Offsets are fixed width, so the header length does not depend on the
        // values. Measure once with zeros, then fill in the real numbers.
        int headerLength = Encoding.UTF8.GetByteCount(MakeHeader(0, 0, 0, 0));
        int startHtmlValue = headerLength;
        int startFragmentValue = startHtmlValue + Encoding.UTF8.GetByteCount(Prefix);
        int endFragmentValue = startFragmentValue + Encoding.UTF8.GetByteCount(fragmentHtml);
        int endHtmlValue = endFragmentValue + Encoding.UTF8.GetByteCount(Suffix);

        return MakeHeader(startHtmlValue, endHtmlValue, startFragmentValue, endFragmentValue)
               + Prefix + fragmentHtml + Suffix;
    }

    /// <summary>
    /// Visible text of an HTML fragment: tags removed, common entities decoded,
    /// whitespace collapsed to single spaces.
    /// </summary>
    public static string ToPlainText(string? html)
    {
        if (string.IsNullOrEmpty(html)) return string.Empty;

        var text = new StringBuilder(html.Length);
        int i = 0;
        while (i < html.Length)
        {
            char c = html[i];

            if (c == '<')
            {
                // Script and style bodies are not content.
                if (html.AsSpan(i).StartsWith("<script", StringComparison.OrdinalIgnoreCase) ||
                    html.AsSpan(i).StartsWith("<style", StringComparison.OrdinalIgnoreCase))
                {
                    string closing = html.AsSpan(i).StartsWith("<style", StringComparison.OrdinalIgnoreCase)
                        ? "</style"
                        : "</script";
                    int close = html.IndexOf(closing, i, StringComparison.OrdinalIgnoreCase);
                    if (close >= 0)
                    {
                        int gt = html.IndexOf('>', close);
                        i = gt < 0 ? html.Length : gt + 1;
                        AppendSpace(text);
                        continue;
                    }
                }

                int end = html.IndexOf('>', i);
                if (end < 0) break;  // unterminated tag: drop the rest
                i = end + 1;
                AppendSpace(text);
                continue;
            }

            if (c == '&')
            {
                i = AppendEntity(html, i, text);
                continue;
            }

            if (c == '\r')
            {
                i++;
                continue;
            }

            if (c == '\n' || c == '\t')
            {
                AppendSpace(text);
                i++;
                continue;
            }

            text.Append(c);
            i++;
        }

        // Collapse runs of spaces and trim the ends.
        var collapsed = new StringBuilder(text.Length);
        bool lastWasSpace = false;
        foreach (var ch in text.ToString())
        {
            if (ch == ' ')
            {
                if (!lastWasSpace && collapsed.Length > 0) collapsed.Append(' ');
                lastWasSpace = true;
            }
            else
            {
                collapsed.Append(ch);
                lastWasSpace = false;
            }
        }
        return collapsed.ToString().TrimEnd();
    }

    private static void AppendSpace(StringBuilder text)
    {
        if (text.Length > 0 && text[^1] != ' ') text.Append(' ');
    }

    private static int AppendEntity(string html, int index, StringBuilder text)
    {
        int semicolon = html.IndexOf(';', index);
        if (semicolon < 0 || semicolon - index > 10)
        {
            text.Append('&');
            return index + 1;
        }

        string name = html[(index + 1)..semicolon];
        switch (name)
        {
            case "amp": text.Append('&'); break;
            case "lt": text.Append('<'); break;
            case "gt": text.Append('>'); break;
            case "quot": text.Append('"'); break;
            case "apos":
            case "#39": text.Append('\''); break;
            case "nbsp": text.Append(' '); break;
            default:
                if (name.Length > 1 && name[0] == '#')
                {
                    int value = -1;
                    bool ok;
                    if (name[1] is 'x' or 'X')
                        ok = int.TryParse(name[2..], System.Globalization.NumberStyles.HexNumber,
                            System.Globalization.CultureInfo.InvariantCulture, out value);
                    else
                        ok = int.TryParse(name[1..], System.Globalization.NumberStyles.Integer,
                            System.Globalization.CultureInfo.InvariantCulture, out value);

                    if (ok && value > 0 && value <= 0x10FFFF && !(value >= 0xD800 && value <= 0xDFFF))
                    {
                        text.Append(char.ConvertFromUtf32(value));
                        break;
                    }
                }
                text.Append(html, index, semicolon - index + 1);
                break;
        }
        return semicolon + 1;
    }

    private static bool TryParseOffset(string value, out int offset)
    {
        offset = -1;
        if (string.IsNullOrEmpty(value) || value.Length > 10) return false;
        foreach (var c in value)
        {
            if (c is < '0' or > '9') return false;
        }
        if (!long.TryParse(value, System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out var parsed))
        {
            return false;
        }
        if (parsed < 0 || parsed > int.MaxValue) return false;
        offset = (int)parsed;
        return true;
    }
}
