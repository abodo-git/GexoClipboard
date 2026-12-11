#include <string>

#include "common/html_format.h"
#include "test_harness.h"

using namespace gxc;

void RunHtmlFormatTests() {
  gxc_test::BeginCase("html: round trip through build and parse");
  {
    const std::string fragment = "<b>Hello</b> world";
    const std::string buffer = BuildHtmlFormat(fragment, "https://example.com/a");
    const HtmlFormatHeader header = ParseHtmlFormatHeader(buffer);
    CHECK(header.ok);
    CHECK_STR_EQ(header.source_url, "https://example.com/a");
    CHECK(header.start_fragment > header.start_html);
    CHECK(header.end_fragment < header.end_html);
    CHECK(static_cast<size_t>(header.end_html) <= buffer.size());

    const HtmlFragment extracted = ExtractHtmlFragment(buffer);
    CHECK(extracted.ok);
    CHECK_STR_EQ(extracted.html, fragment);
    CHECK_STR_EQ(extracted.plain_text, "Hello world");
  }

  gxc_test::BeginCase("html: offsets survive multi-byte content before the fragment");
  {
    // A source URL with non-ASCII bytes shifts every offset; the parser must
    // work in bytes, not characters.
    const std::string fragment = "\xD9\x85\xD8\xB1\xD8\xAD\xD8\xA8\xD8\xA7 GexoClip";
    const std::string buffer =
        BuildHtmlFormat(fragment, "https://example.com/\xD9\x85\xD8\xB1");
    const HtmlFragment extracted = ExtractHtmlFragment(buffer);
    CHECK(extracted.ok);
    CHECK_STR_EQ(extracted.html, fragment);
  }

  gxc_test::BeginCase("html: header without SourceURL");
  {
    const std::string buffer = BuildHtmlFormat("<i>only</i>", "");
    const HtmlFormatHeader header = ParseHtmlFormatHeader(buffer);
    CHECK(header.ok);
    CHECK(header.source_url.empty());
    CHECK_STR_EQ(ExtractHtmlFragment(buffer).html, "<i>only</i>");
  }

  gxc_test::BeginCase("html: Word style header with a version line and no fragment markers");
  {
    // Word and some editors give a document with StartHTML/EndHTML but no
    // fragment offsets. The whole document is the item then.
    std::string doc = "<html><body><p>pasted from Word</p></body></html>";
    char header[256];
    const int start_html = 200;
    const int end_html = start_html + static_cast<int>(doc.size());
    std::snprintf(header, sizeof header,
                  "Version:0.9\r\nStartHTML:%010d\r\nEndHTML:%010d\r\n"
                  "StartFragment:%010d\r\nEndFragment:%010d\r\n",
                  start_html, end_html, 0, 0);
    std::string buffer = header;
    while (buffer.size() < static_cast<size_t>(start_html)) buffer.push_back(' ');
    buffer += doc;
    const HtmlFragment extracted = ExtractHtmlFragment(buffer);
    CHECK(extracted.ok);
    CHECK_STR_EQ(extracted.html, doc);
    CHECK_STR_EQ(extracted.plain_text, "pasted from Word");
  }

  gxc_test::BeginCase("html: plain text strips tags, decodes entities, drops scripts");
  {
    const std::string html =
        "<style>p{color:red}</style><p>a &amp; b &lt;c&gt; &quot;d&quot; &#39;e&#39; "
        "&#x41;</p><script>alert(1)</script><div>tail&nbsp;end</div>";
    const std::string text = HtmlToPlainText(html);
    CHECK_STR_EQ(text, "a & b <c> \"d\" 'e' A tail end");
  }

  gxc_test::BeginCase("html: whitespace collapses and ends are trimmed");
  {
    CHECK_STR_EQ(HtmlToPlainText("  <p>one</p>\n\n   <p>two</p>  "), "one two");
    CHECK_STR_EQ(HtmlToPlainText(""), "");
  }

  gxc_test::BeginCase("html: broken buffers are refused");
  {
    CHECK(!ParseHtmlFormatHeader("").ok);
    CHECK(!ParseHtmlFormatHeader("<html><body>no header</body></html>").ok);

    std::string bad_offsets =
        "Version:0.9\r\nStartHTML:0000000100\r\nEndHTML:0000000200\r\n"
        "StartFragment:0000000900\r\nEndFragment:0000000950\r\n";
    bad_offsets += std::string(100, ' ');
    CHECK(!ParseHtmlFormatHeader(bad_offsets).ok);
    CHECK(!ExtractHtmlFragment(bad_offsets).ok);

    std::string not_a_number =
        "Version:0.9\r\nStartHTML:abcdef\r\nEndHTML:0000000200\r\n";
    CHECK(!ParseHtmlFormatHeader(not_a_number).ok);
  }

  gxc_test::BeginCase("html: inverted fragment offsets are refused");
  {
    std::string buffer = BuildHtmlFormat("<b>x</b>", "");
    const size_t at = buffer.find("StartFragment:");
    buffer[at + 14] = '9';  // push the start past the end
    CHECK(!ExtractHtmlFragment(buffer).ok);
  }
}
