#ifndef GXC_COMMON_DROPFILES_H
#define GXC_COMMON_DROPFILES_H

#include <cstddef>
#include <cstdint>
#include <string>
#include <vector>

namespace gxc {

// Parses a CF_HDROP buffer: a DROPFILES header followed by a double-null
// terminated list of paths. The parser works on UTF-16 code units rather than
// wchar_t so the same code and the same tests run on Windows and on Linux.
//
// The header is 20 bytes: DWORD pFiles (offset of the list from the start of
// the buffer), POINT pt (8 bytes), BOOL fNC (4 bytes), BOOL fWide (4 bytes).
struct DropFilesResult {
  bool ok = false;
  std::string error;
  bool wide = false;
  std::vector<std::string> paths;  // UTF-8, in clipboard order
  bool truncated = false;          // stopped at max_paths
};

DropFilesResult ParseDropFiles(const uint8_t* data, size_t size,
                               size_t max_paths = 1000);

}  // namespace gxc

#endif  // GXC_COMMON_DROPFILES_H
