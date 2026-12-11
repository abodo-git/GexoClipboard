#include "common/html_format.h"

#include <cstdio>
#include <string>

namespace gxc {
namespace {

std::string Trim(const std::string& text) {
  size_t begin = 0;
  size_t end = text.size();
  while (begin < end && (text[begin] == ' ' || text[begin] == '\t')) ++begin;
  while (end > begin && (text[end - 1] == ' ' || text[end - 1] == '\t' ||
                         text[end - 1] == '\r'))
    --end;
  return text.substr(begin, end - begin);
}

bool ParseOffset(const std::string& value, int* out) {
  if (value.empty()) return false;
  long long acc = 0;
  for (char c : value) {
    if (c < '0' || c > '9') return false;
    acc = acc * 10 + (c - '0');
    if (acc > 2000000000LL) return false;
  }
  *out = static_cast<int>(acc);
  return true;
}

void AppendDecodedEntity(const std::string& html, size_t* pos, std::string* out) {
  // *pos points at the '&'. Decodes the common named entities and numeric
  // references; anything unrecognised is kept verbatim.
  const size_t semicolon = html.find(';', *pos);
  if (semicolon == std::string::npos || semicolon - *pos > 10) {
    out->push_back('&');
    ++*pos;
    return;
  }
  const std::string name = html.substr(*pos + 1, semicolon - *pos - 1);
  if (name == "amp") {
    out->push_back('&');
  } else if (name == "lt") {
    out->push_back('<');
  } else if (name == "gt") {
    out->push_back('>');
  } else if (name == "quot") {
    out->push_back('"');
  } else if (name == "apos" || name == "#39") {
    out->push_back('\'');
  } else if (name == "nbsp") {
    out->push_back(' ');
  } else if (name.size() > 1 && name[0] == '#') {
    char32_t cp = 0;
    bool ok = true;
    if (name[1] == 'x' || name[1] == 'X') {
      if (name.size() < 3) ok = false;
      for (size_t i = 2; ok && i < name.size(); ++i) {
        const char c = name[i];
        int digit = -1;
        if (c >= '0' && c <= '9') digit = c - '0';
        else if (c >= 'a' && c <= 'f') digit = c - 'a' + 10;
        else if (c >= 'A' && c <= 'F') digit = c - 'A' + 10;
        else ok = false;
        if (ok) cp = cp * 16 + static_cast<char32_t>(digit);
      }
    } else {
      for (size_t i = 1; ok && i < name.size(); ++i) {
        const char c = name[i];
        if (c < '0' || c > '9') { ok = false; break; }
        cp = cp * 10 + static_cast<char32_t>(c - '0');
      }
    }
    if (ok && cp > 0 && cp <= 0x10FFFF && !(cp >= 0xD800 && cp <= 0xDFFF)) {
      if (cp < 0x80) {
        out->push_back(static_cast<char>(cp));
      } else if (cp < 0x800) {
        out->push_back(static_cast<char>(0xC0 | (cp >> 6)));
        out->push_back(static_cast<char>(0x80 | (cp & 0x3F)));
      } else if (cp < 0x10000) {
        out->push_back(static_cast<char>(0xE0 | (cp >> 12)));
        out->push_back(static_cast<char>(0x80 | ((cp >> 6) & 0x3F)));
        out->push_back(static_cast<char>(0x80 | (cp & 0x3F)));
      } else {
        out->push_back(static_cast<char>(0xF0 | (cp >> 18)));
        out->push_back(static_cast<char>(0x80 | ((cp >> 12) & 0x3F)));
        out->push_back(static_cast<char>(0x80 | ((cp >> 6) & 0x3F)));
        out->push_back(static_cast<char>(0x80 | (cp & 0x3F)));
      }
    } else {
      out->append(html, *pos, semicolon - *pos + 1);
    }
  } else {
    out->append(html, *pos, semicolon - *pos + 1);
  }
  *pos = semicolon + 1;
}

std::string OffsetLine(const char* name, int value) {
  char buffer[64];
  std::snprintf(buffer, sizeof buffer, "%s:%010d\r\n", name, value);
  return std::string(buffer);
}

}  // namespace

HtmlFormatHeader ParseHtmlFormatHeader(const std::string& buffer) {
  HtmlFormatHeader header;
  size_t pos = 0;
  bool saw_any = false;
  while (pos < buffer.size()) {
    const size_t eol = buffer.find('\n', pos);
    if (eol == std::string::npos) break;
    std::string line = buffer.substr(pos, eol - pos);
    if (!line.empty() && line.back() == '\r') line.pop_back();
    if (line.empty()) {
      pos = eol + 1;
      break;
    }
    if (line[0] == '<') break;  // the document started without a blank line
    const size_t colon = line.find(':');
    if (colon == std::string::npos) break;
    const std::string key = line.substr(0, colon);
    const std::string value = Trim(line.substr(colon + 1));
    if (key == "Version") {
      saw_any = true;
    } else if (key == "StartHTML") {
      saw_any = true;
      if (!ParseOffset(value, &header.start_html)) {
        header.error = "StartHTML is not a number";
        return header;
      }
    } else if (key == "EndHTML") {
      if (!ParseOffset(value, &header.end_html)) {
        header.error = "EndHTML is not a number";
        return header;
      }
    } else if (key == "StartFragment") {
      if (!ParseOffset(value, &header.start_fragment)) {
        header.error = "StartFragment is not a number";
        return header;
      }
    } else if (key == "EndFragment") {
      if (!ParseOffset(value, &header.end_fragment)) {
        header.error = "EndFragment is not a number";
        return header;
      }
    } else if (key == "SourceURL") {
      header.source_url = value;
    }
    pos = eol + 1;
  }
  header.header_length = pos;
  if (!saw_any) {
    header.error = "no HTML Format header";
    return header;
  }
  const int size = static_cast<int>(buffer.size());
  if (header.start_fragment >= 0 && header.end_fragment > header.start_fragment) {
    if (header.start_fragment > size || header.end_fragment > size) {
      header.error = "fragment offsets outside the buffer";
      return header;
    }
    header.ok = true;
    return header;
  }
  if (header.start_html >= 0 && header.end_html > header.start_html &&
      header.end_html <= size) {
    header.ok = true;  // no fragment markers: the whole document is the item
    return header;
  }
  header.error = "no usable offsets";
  return header;
}

HtmlFragment ExtractHtmlFragment(const std::string& buffer) {
  HtmlFragment fragment;
  const HtmlFormatHeader header = ParseHtmlFormatHeader(buffer);
  if (!header.ok) {
    fragment.error = header.error;
    return fragment;
  }
  size_t start = 0;
  size_t end = buffer.size();
  if (header.start_fragment >= 0 && header.end_fragment > header.start_fragment) {
    start = static_cast<size_t>(header.start_fragment);
    end = static_cast<size_t>(header.end_fragment);
  } else if (header.start_html >= 0) {
    start = static_cast<size_t>(header.start_html);
    end = static_cast<size_t>(header.end_html);
  }
  if (end > buffer.size() || start > end) {
    fragment.error = "fragment range invalid";
    return fragment;
  }
  fragment.html = buffer.substr(start, end - start);
  fragment.plain_text = HtmlToPlainText(fragment.html);
  fragment.ok = true;
  return fragment;
}

std::string HtmlToPlainText(const std::string& html) {
  std::string out;
  out.reserve(html.size());
  size_t i = 0;
  bool in_tag = false;
  bool in_script = false;
  while (i < html.size()) {
    const char c = html[i];
    if (in_tag) {
      if (c == '>') {
        in_tag = false;
        // A tag boundary can separate words; keep one space.
        if (!out.empty() && out.back() != ' ') out.push_back(' ');
      }
      ++i;
      continue;
    }
    if (c == '<') {
      // Skip <script> and <style> bodies entirely: their text is not content.
      const std::string rest = html.substr(i, 8);
      if (rest.size() >= 7 && (rest.compare(0, 7, "<script") == 0 ||
                               rest.compare(0, 6, "<style") == 0)) {
        const char* closing = rest.compare(0, 6, "<style") == 0 ? "</style" : "</script";
        const size_t close = html.find(closing, i);
        if (close != std::string::npos) {
          const size_t gt = html.find('>', close);
          i = (gt == std::string::npos) ? html.size() : gt + 1;
          if (!out.empty() && out.back() != ' ') out.push_back(' ');
          continue;
        }
      }
      in_tag = true;
      ++i;
      continue;
    }
    if (c == '&') {
      AppendDecodedEntity(html, &i, &out);
      continue;
    }
    if (c == '\r') {
      ++i;
      continue;
    }
    if (c == '\n' || c == '\t') {
      if (!out.empty() && out.back() != ' ') out.push_back(' ');
      ++i;
      continue;
    }
    out.push_back(c);
    ++i;
  }
  (void)in_script;
  // Collapse runs of spaces and trim the ends.
  std::string collapsed;
  collapsed.reserve(out.size());
  bool last_space = false;
  for (char ch : out) {
    if (ch == ' ') {
      if (!last_space && !collapsed.empty()) collapsed.push_back(' ');
      last_space = true;
    } else {
      collapsed.push_back(ch);
      last_space = false;
    }
  }
  while (!collapsed.empty() && collapsed.back() == ' ') collapsed.pop_back();
  return collapsed;
}

std::string BuildHtmlFormat(const std::string& fragment_html,
                            const std::string& source_url) {
  const std::string prefix = "<html><body>\r\n<!--StartFragment-->";
  const std::string suffix = "<!--EndFragment-->\r\n</body></html>";

  const auto make_header = [&](int start_html, int end_html, int start_fragment,
                               int end_fragment) {
    std::string header = "Version:0.9\r\n";
    header += OffsetLine("StartHTML", start_html);
    header += OffsetLine("EndHTML", end_html);
    header += OffsetLine("StartFragment", start_fragment);
    header += OffsetLine("EndFragment", end_fragment);
    if (!source_url.empty()) header += "SourceURL:" + source_url + "\r\n";
    return header;
  };

  // The offsets are fixed width, so the header length does not depend on the
  // values. Measure once with zeros, then fill in the real numbers.
  const std::string probe = make_header(0, 0, 0, 0);
  const int start_html = static_cast<int>(probe.size());
  const int start_fragment = start_html + static_cast<int>(prefix.size());
  const int end_fragment = start_fragment + static_cast<int>(fragment_html.size());
  const int end_html = end_fragment + static_cast<int>(suffix.size());

  return make_header(start_html, end_html, start_fragment, end_fragment) +
         prefix + fragment_html + suffix;
}

}  // namespace gxc
