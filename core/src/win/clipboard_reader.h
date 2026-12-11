#ifndef GXC_WIN_CLIPBOARD_READER_H
#define GXC_WIN_CLIPBOARD_READER_H

#include <string>
#include <vector>

#include "common/capture_model.h"
#include "common/capture_policy.h"

namespace gxc {
namespace win {

struct ClipboardReadResult {
  // kCapture, or the reason the copy must not be recorded. When it is not
  // kCapture, item is empty and nothing about the content was read.
  CaptureDecision decision = CaptureDecision::kCapture;
  CapturedItem item;
  std::string error;  // set when the clipboard could not be read at all
};

// Reads the clipboard once, applying the exclusion flags before any content is
// touched. Opens the clipboard with a bounded retry, so a program holding it
// cannot stall the caller for more than about half a second.
ClipboardReadResult ReadClipboard(const std::vector<std::string>& ignore_list);

// True when the clipboard currently holds something this program would store.
// Cheap: format availability only, no content read.
bool ClipboardHasStorableFormat();

}  // namespace win
}  // namespace gxc

#endif  // GXC_WIN_CLIPBOARD_READER_H
