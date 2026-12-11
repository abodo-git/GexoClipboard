#ifndef GXC_COMMON_HTML_FORMAT_H
#define GXC_COMMON_HTML_FORMAT_H

#include <cstddef>
#include <string>

namespace gxc {

// The "HTML Format" clipboard format is an ASCII header followed by an HTML
// document. The header carries byte offsets into the whole buffer:
//
//   Version:0.9
//   StartHTML:0000000105
//   EndHTML:0000000200
//   StartFragment:0000000140
//   EndFragment:0000000170
//   SourceURL:https://example.com/page
//
// The fragment between StartFragment and EndFragment is the copied selection;
// the rest of the document is page styling. Offsets are bytes, not characters.
struct HtmlFormatHeader {
  bool ok = false;
  std::string error;
  int start_html = -1;
  int end_html = -1;
  int start_fragment = -1;
  int end_fragment = -1;
  std::string source_url;
  size_t header_length = 0;  // bytes before the document itself
};

HtmlFormatHeader ParseHtmlFormatHeader(const std::string& buffer);

struct HtmlFragment {
  bool ok = false;
  std::string error;
  std::string html;        // the fragment, as HTML
  std::string plain_text;  // tags stripped, entities decoded, whitespace collapsed
};

HtmlFragment ExtractHtmlFragment(const std::string& buffer);

// Rebuilds a well-formed "HTML Format" buffer around a fragment, with offsets
// computed for this buffer. Needed when an item goes back to the clipboard.
std::string BuildHtmlFormat(const std::string& fragment_html,
                            const std::string& source_url);

// Visible text of an HTML fragment: tags removed, common entities decoded,
// whitespace runs collapsed to single spaces.
std::string HtmlToPlainText(const std::string& html);

}  // namespace gxc

#endif  // GXC_COMMON_HTML_FORMAT_H
