#include "win/clipboard_reader.h"

#include <windows.h>

#include <cstdint>
#include <string>
#include <utility>
#include <vector>

#include "common/capture_model.h"
#include "common/dropfiles.h"
#include "common/html_format.h"
#include "common/ignore_list.h"
#include "common/utf.h"
#include "win/clipboard_formats.h"

namespace gxc {
namespace win {
namespace {

// Refuse absurd allocations: a program can put a 500 MB blob on the clipboard.
constexpr size_t kMaxRawReadBytes = 16u << 20;
constexpr size_t kMaxTextReadBytes = 8u << 20;
constexpr size_t kMaxUrlReadBytes = 64u << 10;

class ClipboardScope {
 public:
  ClipboardScope() = default;
  ClipboardScope(const ClipboardScope&) = delete;
  ClipboardScope& operator=(const ClipboardScope&) = delete;
  ~ClipboardScope() {
    if (open_) ::CloseClipboard();
  }

  // The clipboard is one shared resource. A program that holds it open would
  // otherwise stall this call forever, so the retries are bounded to about
  // half a second in total (section 6.4 of the plan).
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

std::vector<uint8_t> ReadFormatBytes(UINT format, size_t cap) {
  std::vector<uint8_t> bytes;
  const HANDLE handle = ::GetClipboardData(format);
  if (handle == nullptr) return bytes;
  const SIZE_T size = ::GlobalSize(handle);
  if (size == 0 || size > cap) return bytes;
  const void* data = ::GlobalLock(handle);
  if (data == nullptr) return bytes;
  const auto* first = static_cast<const uint8_t*>(data);
  bytes.assign(first, first + size);
  ::GlobalUnlock(handle);
  return bytes;
}

bool ReadFormatDword(UINT format, uint32_t* value) {
  const std::vector<uint8_t> bytes = ReadFormatBytes(format, 64);
  if (bytes.size() < sizeof(uint32_t)) return false;
  *value = static_cast<uint32_t>(bytes[0]) |
           (static_cast<uint32_t>(bytes[1]) << 8) |
           (static_cast<uint32_t>(bytes[2]) << 16) |
           (static_cast<uint32_t>(bytes[3]) << 24);
  return true;
}

void ReadOwnerFacts(ClipboardFacts* facts) {
  const HWND owner = ::GetClipboardOwner();
  if (owner == nullptr) return;  // some programs set the clipboard and exit
  DWORD pid = 0;
  ::GetWindowThreadProcessId(owner, &pid);
  if (pid == 0) return;
  const HANDLE process =
      ::OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid);
  if (process == nullptr) return;  // protected process: source stays unknown
  wchar_t path[1024];
  DWORD length = 1024;
  if (::QueryFullProcessImageNameW(process, 0, path, &length) && length > 0) {
    const std::string utf8 =
        Utf16ToUtf8(reinterpret_cast<const char16_t*>(path), length);
    facts->source_path = utf8;
    facts->source_exe = AsciiLower(BaseName(utf8));
  }
  ::CloseHandle(process);
}

std::string DecodeUtf16Buffer(const std::vector<uint8_t>& raw, size_t max_units) {
  const size_t units = raw.size() / sizeof(char16_t);
  const auto* text = reinterpret_cast<const char16_t*>(raw.data());
  size_t length = 0;
  while (length < units && length < max_units && text[length] != u'\0') ++length;
  if (length == 0) return std::string();
  return Utf16ToUtf8(text, length);
}

}  // namespace

bool ClipboardHasStorableFormat() {
  if (::IsClipboardFormatAvailable(CF_HDROP)) return true;
  if (::IsClipboardFormatAvailable(CF_UNICODETEXT)) return true;
  const UINT cf_html = ::RegisterClipboardFormatW(kHtmlFormat);
  if (cf_html != 0 && ::IsClipboardFormatAvailable(cf_html)) return true;
  const UINT cf_url = ::RegisterClipboardFormatW(kUrlW);
  if (cf_url != 0 && ::IsClipboardFormatAvailable(cf_url)) return true;
  return false;
}

ClipboardReadResult ReadClipboard(const std::vector<std::string>& ignore_list) {
  ClipboardReadResult result;
  ClipboardScope scope;
  if (!scope.Open()) {
    result.error = "could not open the clipboard";
    return result;
  }

  const UINT cf_exclude = ::RegisterClipboardFormatW(kExcludeFromMonitor);
  const UINT cf_viewer = ::RegisterClipboardFormatW(kViewerIgnore);
  const UINT cf_history = ::RegisterClipboardFormatW(kCanIncludeInHistory);
  const UINT cf_cloud = ::RegisterClipboardFormatW(kCanUploadToCloud);
  const UINT cf_html = ::RegisterClipboardFormatW(kHtmlFormat);
  const UINT cf_url = ::RegisterClipboardFormatW(kUrlW);

  // 1. The flags, before any content is touched. A copy that carries one of
  //    these is refused here, and nothing of it is ever read.
  ClipboardFacts facts;
  facts.has_exclude_from_monitor =
      cf_exclude != 0 && ::IsClipboardFormatAvailable(cf_exclude) != FALSE;
  facts.has_viewer_ignore =
      cf_viewer != 0 && ::IsClipboardFormatAvailable(cf_viewer) != FALSE;
  uint32_t flag_value = 0;
  if (cf_history != 0 && ReadFormatDword(cf_history, &flag_value)) {
    facts.can_include_in_history = flag_value;
  }
  if (cf_cloud != 0 && ReadFormatDword(cf_cloud, &flag_value)) {
    facts.can_upload_to_cloud = flag_value;
  }
  ReadOwnerFacts(&facts);

  result.decision = DecideCapture(facts, ignore_list);
  if (IsSkip(result.decision)) {
    return result;  // no payload read, nothing to store, nothing to log
  }

  // 2. The payload. Files first, then rich text, then a URL, then plain text:
  //    the richest form of the copy wins, and each kind keeps the plain text
  //    that makes it searchable.
  CapturedItem item;
  item.source_exe = facts.source_exe;
  item.source_path = facts.source_path;

  if (::IsClipboardFormatAvailable(CF_HDROP)) {
    const std::vector<uint8_t> raw = ReadFormatBytes(CF_HDROP, kMaxRawReadBytes);
    const DropFilesResult parsed = ParseDropFiles(raw.data(), raw.size(), kMaxPaths);
    if (parsed.ok) {
      item.kind = ItemKind::kFiles;
      item.files = parsed.paths;
      item.truncated = parsed.truncated;
    }
  }

  if (item.kind == ItemKind::kText && cf_html != 0 &&
      ::IsClipboardFormatAvailable(cf_html)) {
    const std::vector<uint8_t> raw = ReadFormatBytes(cf_html, kMaxHtmlBytes);
    if (!raw.empty()) {
      const std::string buffer(reinterpret_cast<const char*>(raw.data()), raw.size());
      const HtmlFormatHeader header = ParseHtmlFormatHeader(buffer);
      const HtmlFragment fragment = ExtractHtmlFragment(buffer);
      if (fragment.ok && !fragment.plain_text.empty()) {
        item.kind = ItemKind::kHtml;
        item.body = fragment.plain_text;                 // searchable text
        item.raw_html = BuildHtmlFormat(fragment.html, header.source_url);
      }
    }
  }

  if (item.kind == ItemKind::kText && cf_url != 0 &&
      ::IsClipboardFormatAvailable(cf_url)) {
    const std::vector<uint8_t> raw = ReadFormatBytes(cf_url, kMaxUrlReadBytes);
    const std::string url = DecodeUtf16Buffer(raw, 4096);
    if (!url.empty()) {
      item.kind = ItemKind::kUrl;
      item.body = url;
    }
  }

  if (item.kind == ItemKind::kText && ::IsClipboardFormatAvailable(CF_UNICODETEXT)) {
    const std::vector<uint8_t> raw =
        ReadFormatBytes(CF_UNICODETEXT, kMaxTextReadBytes);
    const std::string text =
        DecodeUtf16Buffer(raw, kMaxTextReadBytes / sizeof(char16_t));
    if (!text.empty()) {
      item.kind = ItemKind::kText;
      item.body = text;
    }
  }

  if (item.body.empty() && item.files.empty()) {
    result.error = "no storable format on the clipboard";
    return result;
  }

  ApplyCaps(&item);
  item.preview = BuildPreview(item.kind, item.body, item.files);
  result.item = std::move(item);
  return result;
}

}  // namespace win
}  // namespace gxc
