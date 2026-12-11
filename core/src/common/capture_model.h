#ifndef GXC_COMMON_CAPTURE_MODEL_H
#define GXC_COMMON_CAPTURE_MODEL_H

#include <cstddef>
#include <cstdint>
#include <string>
#include <vector>

#include "common/sha256.h"

namespace gxc {

// Size caps, so one pathological copy cannot fill the disk or the heap.
// Section 6.5 of the plan.
constexpr size_t kMaxTextBytes = 1u << 20;   // 1 MB
constexpr size_t kMaxHtmlBytes = 2u << 20;   // 2 MB
constexpr size_t kMaxPaths = 1000;
constexpr size_t kPreviewChars = 500;
constexpr int64_t kBurstWindowMs = 3000;

enum class ItemKind { kText = 0, kFiles, kHtml, kUrl, kImage };

const char* ItemKindName(ItemKind kind);
bool ParseItemKind(const std::string& name, ItemKind* out);

struct CapturedItem {
  ItemKind kind = ItemKind::kText;
  std::string body;       // text, or the HTML fragment
  std::string raw_html;   // rebuilt "HTML Format" payload, for HTML items
  std::string preview;    // what the list shows, at most kPreviewChars
  std::vector<std::string> files;
  std::string source_exe;
  std::string source_path;
  uint64_t size_bytes = 0;
  bool truncated = false;
};

// Applies the caps to the item and returns true when something was cut.
bool ApplyCaps(CapturedItem* item);

// A single-line preview: whitespace collapsed, cut at kPreviewChars.
std::string BuildPreview(ItemKind kind, const std::string& body,
                         const std::vector<std::string>& files);

// Content identity: the kind plus the payload that would be pasted back. Two
// copies with the same identity are one row.
Sha256Digest ItemHash(const CapturedItem& item);

enum class DuplicateAction {
  kInsert = 0,  // new content
  kTouch,       // known content: bump last_used_at, move to the top
  kIgnoreBurst, // same content again within the burst window: do nothing
};

DuplicateAction DecideDuplicate(bool exists, int64_t now_ms,
                                int64_t existing_last_capture_ms,
                                int64_t burst_window_ms = kBurstWindowMs);

}  // namespace gxc

#endif  // GXC_COMMON_CAPTURE_MODEL_H
