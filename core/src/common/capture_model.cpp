#include "common/capture_model.h"

#include <cstring>

namespace gxc {
namespace {

bool IsContinuationByte(char c) {
  return (static_cast<unsigned char>(c) & 0xC0) == 0x80;
}

// Cuts a UTF-8 string at or before a byte limit without splitting a character.
std::string TruncateUtf8(const std::string& text, size_t limit) {
  if (text.size() <= limit) return text;
  size_t cut = limit;
  while (cut > 0 && IsContinuationByte(text[cut])) --cut;
  return text.substr(0, cut);
}

bool IsSpace(char c) {
  return c == ' ' || c == '\t' || c == '\r' || c == '\n' || c == '\f' || c == '\v';
}

}  // namespace

const char* ItemKindName(ItemKind kind) {
  switch (kind) {
    case ItemKind::kText: return "text";
    case ItemKind::kFiles: return "files";
    case ItemKind::kHtml: return "html";
    case ItemKind::kUrl: return "url";
    case ItemKind::kImage: return "image";
  }
  return "text";
}

bool ParseItemKind(const std::string& name, ItemKind* out) {
  if (name == "text") { *out = ItemKind::kText; return true; }
  if (name == "files") { *out = ItemKind::kFiles; return true; }
  if (name == "html") { *out = ItemKind::kHtml; return true; }
  if (name == "url") { *out = ItemKind::kUrl; return true; }
  if (name == "image") { *out = ItemKind::kImage; return true; }
  return false;
}

bool ApplyCaps(CapturedItem* item) {
  if (item == nullptr) return false;
  bool cut = false;
  item->size_bytes = item->body.size();
  for (const std::string& file : item->files) item->size_bytes += file.size();

  if (item->kind == ItemKind::kHtml) {
    if (item->body.size() > kMaxHtmlBytes) {
      item->body = TruncateUtf8(item->body, kMaxHtmlBytes);
      item->raw_html.clear();
      cut = true;
    }
  } else if (item->kind != ItemKind::kFiles && item->kind != ItemKind::kImage) {
    if (item->body.size() > kMaxTextBytes) {
      item->body = TruncateUtf8(item->body, kMaxTextBytes);
      cut = true;
    }
  }
  if (item->files.size() > kMaxPaths) {
    item->files.resize(kMaxPaths);
    cut = true;
  }
  if (cut) item->truncated = true;
  return cut;
}

std::string BuildPreview(ItemKind kind, const std::string& body,
                         const std::vector<std::string>& files) {
  std::string source;
  if (kind == ItemKind::kFiles) {
    if (files.empty()) return std::string();
    source = files.front();
    if (files.size() > 1) {
      source += " (+" + std::to_string(files.size() - 1) + " more)";
    }
  } else {
    source = body;
  }

  std::string collapsed;
  collapsed.reserve(source.size() < kPreviewChars * 4 ? source.size()
                                                     : kPreviewChars * 4);
  bool last_space = false;
  for (char c : source) {
    if (IsSpace(c)) {
      if (!collapsed.empty() && !last_space) collapsed.push_back(' ');
      last_space = true;
    } else {
      collapsed.push_back(c);
      last_space = false;
    }
    if (collapsed.size() >= kPreviewChars * 4) break;
  }
  while (!collapsed.empty() && collapsed.back() == ' ') collapsed.pop_back();
  return TruncateUtf8(collapsed, kPreviewChars);
}

Sha256Digest ItemHash(const CapturedItem& item) {
  std::string payload;
  payload.reserve(item.body.size() + 32);
  payload += ItemKindName(item.kind);
  payload.push_back('\0');
  if (item.kind == ItemKind::kFiles) {
    for (size_t i = 0; i < item.files.size(); ++i) {
      if (i > 0) payload.push_back('\n');
      payload += item.files[i];
    }
  } else {
    payload += item.body;
  }
  return Sha256Of(payload);
}

DuplicateAction DecideDuplicate(bool exists, int64_t now_ms,
                                int64_t existing_last_capture_ms,
                                int64_t burst_window_ms) {
  if (!exists) return DuplicateAction::kInsert;
  if (now_ms - existing_last_capture_ms < burst_window_ms) {
    return DuplicateAction::kIgnoreBurst;
  }
  return DuplicateAction::kTouch;
}

}  // namespace gxc
