#include "common/dropfiles.h"

#include "common/utf.h"

namespace gxc {
namespace {

uint32_t ReadU32Le(const uint8_t* p) {
  return static_cast<uint32_t>(p[0]) | (static_cast<uint32_t>(p[1]) << 8) |
         (static_cast<uint32_t>(p[2]) << 16) |
         (static_cast<uint32_t>(p[3]) << 24);
}

constexpr size_t kHeaderSize = 20;

}  // namespace

DropFilesResult ParseDropFiles(const uint8_t* data, size_t size,
                               size_t max_paths) {
  DropFilesResult result;
  if (data == nullptr || size < kHeaderSize) {
    result.error = "buffer smaller than the DROPFILES header";
    return result;
  }
  const uint32_t list_offset = ReadU32Le(data);
  const uint32_t wide_flag = ReadU32Le(data + 16);
  if (list_offset < kHeaderSize || list_offset >= size) {
    result.error = "file list offset outside the buffer";
    return result;
  }
  result.wide = wide_flag != 0;
  const uint8_t* list = data + list_offset;
  const size_t available = size - list_offset;
  result.ok = true;

  if (result.wide) {
    const size_t units = available / 2;
    const char16_t* text = reinterpret_cast<const char16_t*>(list);
    size_t start = 0;
    for (size_t i = 0; i < units; ++i) {
      if (text[i] != u'\0') continue;
      if (i == start) break;  // the list ends with an empty string
      if (result.paths.size() >= max_paths) {
        result.truncated = true;
        break;
      }
      result.paths.push_back(Utf16ToUtf8(text + start, i - start));
      start = i + 1;
    }
  } else {
    // ANSI lists are rare (Explorer always sets fWide). Bytes are taken as
    // Latin-1 so the parser cannot fail; the Windows layer re-reads narrow
    // lists through MultiByteToWideChar when it needs the real code page.
    size_t start = 0;
    for (size_t i = 0; i < available; ++i) {
      if (list[i] != 0) continue;
      if (i == start) break;
      if (result.paths.size() >= max_paths) {
        result.truncated = true;
        break;
      }
      std::string path;
      path.reserve(i - start);
      for (size_t k = start; k < i; ++k) path.push_back(static_cast<char>(list[k]));
      result.paths.push_back(path);
      start = i + 1;
    }
  }

  if (result.paths.empty()) {
    result.ok = false;
    result.error = "no paths in the list";
  }
  return result;
}

}  // namespace gxc
