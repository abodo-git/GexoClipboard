#include "win/capture_worker.h"

#include <chrono>
#include <utility>

#include "common/capture_policy.h"
#include "win/clipboard_reader.h"

namespace gxc {
namespace win {
namespace {

// How long the clipboard has to stay quiet before it is read (section 6.3).
constexpr int kQuietMs = 120;

int64_t NowMs() {
  return std::chrono::duration_cast<std::chrono::milliseconds>(
             std::chrono::steady_clock::now().time_since_epoch())
      .count();
}

}  // namespace

CaptureWorker::~CaptureWorker() { Stop(); }

void CaptureWorker::Start(Sink sink, std::vector<std::string> ignore_list) {
  Stop();
  {
    std::lock_guard<std::mutex> lock(mutex_);
    sink_ = std::move(sink);
    ignore_list_ = std::move(ignore_list);
    stop_ = false;
    pending_ = false;
  }
  thread_ = std::thread([this]() { ThreadMain(); });
  thread_id_ = thread_.get_id();
}

void CaptureWorker::Stop() {
  {
    std::lock_guard<std::mutex> lock(mutex_);
    stop_ = true;
  }
  wake_.notify_all();
  if (thread_.joinable()) thread_.join();
}

void CaptureWorker::OnClipboardChanged(unsigned long sequence) {
  {
    std::lock_guard<std::mutex> lock(mutex_);
    ++stats_.updates;
    pending_ = true;
    pending_sequence_ = sequence;
  }
  wake_.notify_one();
}

void CaptureWorker::NoteOwnWrite(unsigned long sequence) {
  std::lock_guard<std::mutex> lock(mutex_);
  own_sequence_ = sequence;
  have_own_sequence_ = true;
}

CaptureWorker::Stats CaptureWorker::stats() const {
  std::lock_guard<std::mutex> lock(mutex_);
  return stats_;
}

void CaptureWorker::ThreadMain() {
  for (;;) {
    unsigned long sequence = 0;
    {
      std::unique_lock<std::mutex> lock(mutex_);
      wake_.wait(lock, [this]() { return stop_ || pending_; });
      if (stop_ && !pending_) return;

      // Quiet period. Every new update restarts it, so one copy that arrives as
      // three updates is read once.
      while (!stop_) {
        if (wake_.wait_for(lock, std::chrono::milliseconds(kQuietMs)) ==
            std::cv_status::timeout) {
          break;
        }
      }
      if (stop_) return;

      sequence = pending_sequence_;
      pending_ = false;

      if (have_last_handled_ && sequence == last_handled_sequence_) {
        ++stats_.repeated;
        continue;
      }
      last_handled_sequence_ = sequence;
      have_last_handled_ = true;

      if (have_own_sequence_ && sequence == own_sequence_) {
        ++stats_.own_writes;
        continue;
      }
    }

    const ClipboardReadResult result = ReadClipboard(ignore_list_);

    if (IsSkip(result.decision)) {
      std::lock_guard<std::mutex> lock(mutex_);
      if (result.decision == CaptureDecision::kSkipIgnoreList) {
        ++stats_.skipped_ignore;
      } else {
        ++stats_.skipped_flag;
      }
      continue;
    }
    if (!result.error.empty()) {
      std::lock_guard<std::mutex> lock(mutex_);
      ++stats_.unreadable;
      continue;
    }

    const Sha256Digest hash = ItemHash(result.item);
    const int64_t now = NowMs();
    {
      std::lock_guard<std::mutex> lock(mutex_);
      if (have_last_hash_ && hash == last_hash_ &&
          DecideDuplicate(true, now, last_capture_ms_) ==
              DuplicateAction::kIgnoreBurst) {
        ++stats_.bursts;
        continue;
      }
      last_hash_ = hash;
      have_last_hash_ = true;
      last_capture_ms_ = now;
      ++stats_.captured;
    }

    Sink sink;
    {
      std::lock_guard<std::mutex> lock(mutex_);
      sink = sink_;
    }
    if (sink) sink(result.item);
  }
}

}  // namespace win
}  // namespace gxc
