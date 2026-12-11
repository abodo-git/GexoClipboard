#ifndef GXC_WIN_CAPTURE_WORKER_H
#define GXC_WIN_CAPTURE_WORKER_H

#include <atomic>
#include <condition_variable>
#include <cstdint>
#include <functional>
#include <mutex>
#include <string>
#include <vector>

#include "common/capture_model.h"

namespace gxc {
namespace win {

// Turns clipboard update signals into captured items.
//
// One update is only the start of a copy: Office writes text, HTML and RTF one
// after another, and some programs empty the clipboard before filling it. So
// the worker waits for the clipboard to be quiet for a moment, then reads once.
// It also drops the update its own paste-back produced, and it never re-reads a
// sequence number it has already handled.
class CaptureWorker {
 public:
  using Sink = std::function<void(const CapturedItem& item)>;

  struct Stats {
    uint64_t updates = 0;         // WM_CLIPBOARDUPDATE signals seen
    uint64_t own_writes = 0;      // skipped: our own paste-back
    uint64_t repeated = 0;        // skipped: sequence number already handled
    uint64_t captured = 0;
    uint64_t skipped_flag = 0;    // refused by an exclusion flag
    uint64_t skipped_ignore = 0;  // refused by the ignore list
    uint64_t bursts = 0;          // same content again inside the burst window
    uint64_t unreadable = 0;      // nothing storable, or the clipboard stayed shut
  };

  CaptureWorker() = default;
  CaptureWorker(const CaptureWorker&) = delete;
  CaptureWorker& operator=(const CaptureWorker&) = delete;
  ~CaptureWorker();

  void Start(Sink sink, std::vector<std::string> ignore_list);
  void Stop();

  // Called from the listener thread with the clipboard sequence number.
  void OnClipboardChanged(unsigned long sequence);

  // Called by the code that puts an item back on the clipboard, so the copy it
  // produces is not recorded as his (section 6.7).
  void NoteOwnWrite(unsigned long sequence);

  Stats stats() const;

 private:
  void ThreadMain();

  Sink sink_;
  std::vector<std::string> ignore_list_;
  std::thread thread_;
  mutable std::mutex mutex_;
  std::condition_variable wake_;
  bool stop_ = false;
  bool pending_ = false;
  unsigned long pending_sequence_ = 0;
  unsigned long last_handled_sequence_ = 0;
  bool have_last_handled_ = false;
  unsigned long own_sequence_ = 0;
  bool have_own_sequence_ = false;
  Sha256Digest last_hash_{};
  bool have_last_hash_ = false;
  int64_t last_capture_ms_ = 0;
  Stats stats_;
  std::thread::id thread_id_;
};

}  // namespace win
}  // namespace gxc

#endif  // GXC_WIN_CAPTURE_WORKER_H
