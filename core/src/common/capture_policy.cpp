#include "common/capture_policy.h"

#include "common/ignore_list.h"

namespace gxc {

const char* DecisionName(CaptureDecision decision) {
  switch (decision) {
    case CaptureDecision::kCapture: return "capture";
    case CaptureDecision::kSkipExcludeFlag: return "skip_exclude_flag";
    case CaptureDecision::kSkipViewerIgnore: return "skip_viewer_ignore";
    case CaptureDecision::kSkipHistoryFlag: return "skip_history_flag";
    case CaptureDecision::kSkipCloudFlag: return "skip_cloud_flag";
    case CaptureDecision::kSkipIgnoreList: return "skip_ignore_list";
  }
  return "unknown";
}

bool IsSkip(CaptureDecision decision) {
  return decision != CaptureDecision::kCapture;
}

CaptureDecision DecideCapture(const ClipboardFacts& facts,
                             const std::vector<std::string>& ignore_list) {
  // 1. ExcludeClipboardContentFromMonitorProcessing. Any data under this format
  //    means the source asked every history tool to forget the copy.
  if (facts.has_exclude_from_monitor) return CaptureDecision::kSkipExcludeFlag;

  // 2. Clipboard Viewer Ignore, the older convention KeePass and others use.
  if (facts.has_viewer_ignore) return CaptureDecision::kSkipViewerIgnore;

  // 3. CanIncludeInClipboardHistory = 0: not for local history either.
  if (facts.can_include_in_history.has_value() &&
      facts.can_include_in_history.value() == 0) {
    return CaptureDecision::kSkipHistoryFlag;
  }

  // 4. CanUploadToCloudClipboard = 0. A local-only tool could argue this one
  //    does not apply to it, since the source only asked not to sync. We skip
  //    anyway: the source marked the copy as not-for-redistribution, and a
  //    local database that any program running as him can read is
  //    redistribution enough. Being stricter than asked costs one entry.
  if (facts.can_upload_to_cloud.has_value() &&
      facts.can_upload_to_cloud.value() == 0) {
    return CaptureDecision::kSkipCloudFlag;
  }

  // 5. The per-application ignore list.
  if (!ignore_list.empty()) {
    IgnoreList list(ignore_list);
    if (list.Matches(facts.source_exe, facts.source_path)) {
      return CaptureDecision::kSkipIgnoreList;
    }
  }

  return CaptureDecision::kCapture;
}

}  // namespace gxc
