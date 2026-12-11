#include "win/clipboard_listener.h"

#include <windows.h>

#include <future>
#include <memory>
#include <string>
#include <utility>

namespace gxc {
namespace win {
namespace {

constexpr wchar_t kClassName[] = L"GexoClipClipboardListenerWindow";
constexpr UINT kStopMessage = WM_APP + 17;

}  // namespace

// Defined here so the header stays free of Windows types.
struct ClipboardListener::State {
  ClipboardListener::Callback callback;
  ClipboardListener* owner = nullptr;
};

namespace {

LRESULT CALLBACK ListenerWindowProc(HWND window, UINT message, WPARAM wparam,
                                    LPARAM lparam) {
  if (message == WM_CLIPBOARDUPDATE) {
    auto* state = reinterpret_cast<ClipboardListener::State*>(
        ::GetWindowLongPtrW(window, GWLP_USERDATA));
    if (state != nullptr && state->callback) {
      // Only the sequence number is read here: this runs on the listener
      // thread and must return immediately.
      state->callback(static_cast<unsigned long>(::GetClipboardSequenceNumber()));
    }
    return 0;
  }
  if (message == kStopMessage) {
    ::PostQuitMessage(0);
    return 0;
  }
  return ::DefWindowProcW(window, message, wparam, lparam);
}

}  // namespace

ClipboardListener::~ClipboardListener() { Stop(); }

bool ClipboardListener::Start(Callback callback, std::string* error) {
  if (running_.load()) return true;
  if (thread_.joinable()) thread_.join();
  auto* state = new State();
  state->callback = std::move(callback);
  state->owner = this;
  state_ = state;

  auto started = std::make_shared<std::promise<std::string>>();
  std::future<std::string> result = started->get_future();
  thread_ = std::thread([this, started]() {
    ThreadMain();
    started->set_value(start_error_);
  });
  const std::string start_error = result.get();
  if (!start_error.empty()) {
    if (error != nullptr) *error = start_error;
    if (thread_.joinable()) thread_.join();
    delete state_;
    state_ = nullptr;
    return false;
  }
  return true;
}

void ClipboardListener::ThreadMain() {
  const HINSTANCE instance = ::GetModuleHandleW(nullptr);

  WNDCLASSEXW window_class = {};
  window_class.cbSize = sizeof window_class;
  window_class.lpfnWndProc = &ListenerWindowProc;
  window_class.hInstance = instance;
  window_class.lpszClassName = kClassName;
  if (::RegisterClassExW(&window_class) == 0 &&
      ::GetLastError() != ERROR_CLASS_ALREADY_EXISTS) {
    start_error_ = "could not register the listener window class";
    return;
  }

  // A message-only window: it has no visuals and is never shown.
  const HWND window = ::CreateWindowExW(0, kClassName, L"GexoClip listener", 0, 0, 0,
                                        0, 0, HWND_MESSAGE, nullptr, instance, nullptr);
  if (window == nullptr) {
    start_error_ = "could not create the listener window";
    return;
  }
  window_.store(window);
  ::SetWindowLongPtrW(window, GWLP_USERDATA,
                      reinterpret_cast<LONG_PTR>(state_));

  if (!::AddClipboardFormatListener(window)) {
    start_error_ = "AddClipboardFormatListener failed";
    ::DestroyWindow(window);
    window_.store(nullptr);
    return;
  }

  running_.store(true);

  MSG message;
  while (::GetMessageW(&message, nullptr, 0, 0) > 0) {
    ::TranslateMessage(&message);
    ::DispatchMessageW(&message);
  }

  ::RemoveClipboardFormatListener(window);
  ::DestroyWindow(window);
  window_.store(nullptr);
  running_.store(false);
}

void ClipboardListener::Stop() {
  const HWND window = static_cast<HWND>(window_.load());
  if (window != nullptr) ::PostMessageW(window, kStopMessage, 0, 0);
  if (thread_.joinable()) thread_.join();
  running_.store(false);
}

}  // namespace win
}  // namespace gxc
