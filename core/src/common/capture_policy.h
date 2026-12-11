#ifndef GXC_COMMON_CAPTURE_POLICY_H
#define GXC_COMMON_CAPTURE_POLICY_H

#include <cstdint>
#include <optional>
#include <string>
#include <vector>

namespace gxc {

// What the clipboard reports about a copy, before any content is read.
//
// The four exclusion formats are the whole point of this type: a password
// manager sets one or more of them so that history tools skip the copy. The
// decision below must be made from these facts alone, so the secret is never
// read into this process.
struct ClipboardFacts {
  bool has_exclude_from_monitor = false;      // ExcludeClipboardContentFromMonitorProcessing
  bool has_viewer_ignore = false;             // Clipboard Viewer Ignore
  std::optional<uint32_t> can_include_in_history;  // CanIncludeInClipboardHistory
  std::optional<uint32_t> can_upload_to_cloud;     // CanUploadToCloudClipboard
  std::string source_exe;   // lowercase executable name, empty when unknown
  std::string source_path;  // full path, used only by path-based ignore entries
};

enum class CaptureDecision {
  kCapture = 0,
  kSkipExcludeFlag,
  kSkipViewerIgnore,
  kSkipHistoryFlag,
  kSkipCloudFlag,
  kSkipIgnoreList,
};

const char* DecisionName(CaptureDecision decision);

// Decides whether a copy may be recorded. Order is deliberate: the flag checks
// come before the ignore list, so a flagged copy is refused even when the
// source program is unknown.
CaptureDecision DecideCapture(const ClipboardFacts& facts,
                             const std::vector<std::string>& ignore_list);

// True when the decision means "record nothing at all".
bool IsSkip(CaptureDecision decision);

}  // namespace gxc

#endif  // GXC_COMMON_CAPTURE_POLICY_H
