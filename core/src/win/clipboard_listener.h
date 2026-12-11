#ifndef GXC_WIN_CLIPBOARD_LISTENER_H
#define GXC_WIN_CLIPBOARD_LISTENER_H

#include <atomic>
#include <functional>
#include <string>
#include <thread>

namespace gxc {
namespace win {

// Owns the message-only window that receives WM_CLIPBOARDUPDATE.
//
// The window and its message loop live on their own thread, and the callback
// runs on that thread. The callback must return quickly: Windows coalesces
// clipboard updates for a window whose message loop is busy, so anything slow
// there loses copies. CaptureWorker does the slow work on another thread.
class ClipboardListener {
 public:
  using Callback = std::function<void(unsigned long sequence)>;

  // Holds the callback for the window procedure, which is a free function and
  // so cannot reach a private member. Defined in the .cpp.
  struct State;

  ClipboardListener() = default;
  ClipboardListener(const ClipboardListener&) = delete;
  ClipboardListener& operator=(const ClipboardListener&) = delete;
  ~ClipboardListener();

  bool Start(Callback callback, std::string* error);
  void Stop();
  bool running() const { return running_.load(); }

 private:
  void ThreadMain();

  State* state_ = nullptr;
  std::thread thread_;
  std::atomic<bool> running_{false};
  std::atomic<void*> window_{nullptr};  // HWND, as void* so this header stays portable
  std::string start_error_;
};

}  // namespace win
}  // namespace gxc

#endif  // GXC_WIN_CLIPBOARD_LISTENER_H
