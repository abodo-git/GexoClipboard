#include "win/clipboard_writer.h"

#include <windows.h>

#include <cstdint>
#include <cstring>
#include <string>
#include <vector>

#include "common/html_format.h"
#include "common/utf.h"
#include "win/clipboard_formats.h"

namespace gxc {
namespace win {
namespace {

class ClipboardScope {
 public:
  ClipboardScope() = default;
  ClipboardScope(const ClipboardScope&) = delete;
  ClipboardScope& operator=(const ClipboardScope&) = delete;
  ~ClipboardScope() {
    if (open_) ::CloseClipboard();
  }
  bool Open() {
    for (int attempt = 0; attempt < 12; ++attempt) {
      if (::OpenClipboard(nullptr)) {
        open_ = true;
        return true;
      }
      ::Sleep(static_cast<DWORD>(15 + attempt * 5));
    }
    return false;
  }

 private:
  bool open_ = false;
};

bool PutBytes(UINT format, const void* data, size_t size) {
  if (data == nullptr || size == 0) return false;
  HGLOBAL block = ::GlobalAlloc(GMEM_MOVEABLE, size);
  if (block == nullptr) return false;
  void* target = ::GlobalLock(block);
  if (target == nullptr) {
    ::GlobalFree(block);
    return false;
  }
  std::memcpy(target, data, size);
  ::GlobalUnlock(block);
  if (::SetClipboardData(format, block) == nullptr) {
    ::GlobalFree(block);  // the clipboard did not take ownership
    return false;
  }
  return true;
}

std::vector<uint8_t> EncodeUtf16Z(const std::string& utf8) {
  const std::u16string units = Utf8ToUtf16(utf8);
  std::vector<uint8_t> bytes(units.size() * 2 + 2, 0);
  for (size_t i = 0; i < units.size(); ++i) {
    bytes[i * 2] = static_cast<uint8_t>(units[i] & 0xFF);
    bytes[i * 2 + 1] = static_cast<uint8_t>((units[i] >> 8) & 0xFF);
  }
  return bytes;
}

void PutU32(std::vector<uint8_t>* out, uint32_t value) {
  out->push_back(static_cast<uint8_t>(value & 0xFF));
  out->push_back(static_cast<uint8_t>((value >> 8) & 0xFF));
  out->push_back(static_cast<uint8_t>((value >> 16) & 0xFF));
  out->push_back(static_cast<uint8_t>((value >> 24) & 0xFF));
}

}  // namespace

unsigned long ClipboardSequenceNumber() {
  return static_cast<unsigned long>(::GetClipboardSequenceNumber());
}

bool SetClipboardText(const std::string& utf8, std::string* error) {
  const std::vector<uint8_t> bytes = EncodeUtf16Z(utf8);
  ClipboardScope scope;
  if (!scope.Open()) {
    if (error != nullptr) *error = "could not open the clipboard";
    return false;
  }
  ::EmptyClipboard();
  if (!PutBytes(CF_UNICODETEXT, bytes.data(), bytes.size())) {
    if (error != nullptr) *error = "could not put the text on the clipboard";
    return false;
  }
  return true;
}

bool SetClipboardHtml(const std::string& fragment_html, const std::string& source_url,
                      std::string* error) {
  const std::string buffer = BuildHtmlFormat(fragment_html, source_url);
  const std::string plain = HtmlToPlainText(fragment_html);
  const std::vector<uint8_t> plain_bytes = EncodeUtf16Z(plain);
  const UINT cf_html = ::RegisterClipboardFormatW(kHtmlFormat);
  if (cf_html == 0) {
    if (error != nullptr) *error = "could not register the HTML clipboard format";
    return false;
  }
  ClipboardScope scope;
  if (!scope.Open()) {
    if (error != nullptr) *error = "could not open the clipboard";
    return false;
  }
  ::EmptyClipboard();
  if (!PutBytes(cf_html, buffer.data(), buffer.size())) {
    if (error != nullptr) *error = "could not put the HTML on the clipboard";
    return false;
  }
  // Plain text as well: not every target reads HTML.
  if (!plain.empty()) {
    PutBytes(CF_UNICODETEXT, plain_bytes.data(), plain_bytes.size());
  }
  return true;
}

bool SetClipboardFiles(const std::vector<std::string>& paths_utf8, std::string* error) {
  if (paths_utf8.empty()) {
    if (error != nullptr) *error = "no paths to put on the clipboard";
    return false;
  }
  // DROPFILES: 20-byte header, then the wide paths, each null terminated, with
  // one more null at the end.
  std::vector<uint8_t> buffer;
  PutU32(&buffer, 20);  // pFiles
  PutU32(&buffer, 0);   // pt.x
  PutU32(&buffer, 0);   // pt.y
  PutU32(&buffer, 0);   // fNC
  PutU32(&buffer, 1);   // fWide
  for (const std::string& path : paths_utf8) {
    const std::u16string units = Utf8ToUtf16(path);
    for (char16_t unit : units) {
      buffer.push_back(static_cast<uint8_t>(unit & 0xFF));
      buffer.push_back(static_cast<uint8_t>((unit >> 8) & 0xFF));
    }
    buffer.push_back(0);
    buffer.push_back(0);
  }
  buffer.push_back(0);
  buffer.push_back(0);

  ClipboardScope scope;
  if (!scope.Open()) {
    if (error != nullptr) *error = "could not open the clipboard";
    return false;
  }
  ::EmptyClipboard();
  if (!PutBytes(CF_HDROP, buffer.data(), buffer.size())) {
    if (error != nullptr) *error = "could not put the file list on the clipboard";
    return false;
  }
  return true;
}

}  // namespace win
}  // namespace gxc
