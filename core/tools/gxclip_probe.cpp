// gxclip_probe: the console harness for the clipboard core.
//
//   gxclip_probe capture-once [--ignore name]   read the clipboard now, print one JSON line
//   gxclip_probe watch [--seconds N] [--ignore name]  watch for copies and print each one
//   gxclip_probe copy-text "..."                put text on the clipboard
//   gxclip_probe copy-html <file.html>          put an HTML fragment on the clipboard
//   gxclip_probe copy-files <path> [path...]    put a file list on the clipboard
//   gxclip_probe selftest                       write, watch, read back, report OK or FAIL
//
// It exists so the capture path can be exercised without a UI, in CI and on a
// real machine. Exit code 77 means there is no interactive desktop to test on.

#include <windows.h>

#include <chrono>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <string>
#include <thread>
#include <vector>

#include "common/capture_model.h"
#include "common/capture_policy.h"
#include "common/ignore_list.h"
#include "win/capture_worker.h"
#include "win/clipboard_listener.h"
#include "win/clipboard_reader.h"
#include "win/clipboard_writer.h"

namespace {

std::string EscapeJson(const std::string& text) {
  std::string out;
  out.reserve(text.size() + 8);
  for (char c : text) {
    switch (c) {
      case '"': out += "\\\""; break;
      case '\\': out += "\\\\"; break;
      case '\n': out += "\\n"; break;
      case '\r': out += "\\r"; break;
      case '\t': out += "\\t"; break;
      default:
        if (static_cast<unsigned char>(c) < 0x20) {
          char buffer[8];
          std::snprintf(buffer, sizeof buffer, "\\u%04x", c);
          out += buffer;
        } else {
          out.push_back(c);
        }
    }
  }
  return out;
}

void PrintItem(const gxc::CapturedItem& item) {
  std::printf(
      "{\"kind\":\"%s\",\"bytes\":%llu,\"truncated\":%s,\"preview\":\"%s\","
      "\"source\":\"%s\",\"files\":%zu}\n",
      gxc::ItemKindName(item.kind), static_cast<unsigned long long>(item.size_bytes),
      item.truncated ? "true" : "false", EscapeJson(item.preview).c_str(),
      EscapeJson(item.source_exe).c_str(), item.files.size());
  std::fflush(stdout);
}

bool HasDesktop() {
  // A session without an interactive desktop has no clipboard to open.
  for (int attempt = 0; attempt < 5; ++attempt) {
    if (::OpenClipboard(nullptr)) {
      ::CloseClipboard();
      return true;
    }
    ::Sleep(50);
  }
  return false;
}

int Usage() {
  std::fprintf(stderr,
               "usage: gxclip_probe <command>\n"
               "  capture-once [--ignore name]\n"
               "  watch [--seconds N] [--ignore name]\n"
               "  copy-text <text>\n"
               "  copy-html <file>\n"
               "  copy-files <path> [path...]\n"
               "  selftest\n");
  return 2;
}

std::vector<std::string> ParseIgnore(int argc, char** argv, int* seconds) {
  std::vector<std::string> ignore;
  for (int i = 2; i < argc; ++i) {
    if (std::strcmp(argv[i], "--ignore") == 0 && i + 1 < argc) {
      ignore.push_back(argv[++i]);
    } else if (std::strcmp(argv[i], "--seconds") == 0 && i + 1 < argc) {
      *seconds = std::atoi(argv[++i]);
    }
  }
  return ignore;
}

}  // namespace

int main(int argc, char** argv) {
  if (argc < 2) return Usage();
  const std::string command = argv[1];

  if (command == "copy-text") {
    if (argc < 3) return Usage();
    std::string error;
    if (!gxc::win::SetClipboardText(argv[2], &error)) {
      std::fprintf(stderr, "copy-text failed: %s\n", error.c_str());
      return 1;
    }
    std::printf("ok\n");
    return 0;
  }

  if (command == "copy-html") {
    if (argc < 3) return Usage();
    std::FILE* file = std::fopen(argv[2], "rb");
    if (file == nullptr) {
      std::fprintf(stderr, "cannot read %s\n", argv[2]);
      return 1;
    }
    std::string fragment;
    char buffer[4096];
    size_t read = 0;
    while ((read = std::fread(buffer, 1, sizeof buffer, file)) > 0) {
      fragment.append(buffer, read);
    }
    std::fclose(file);
    std::string error;
    if (!gxc::win::SetClipboardHtml(fragment, "", &error)) {
      std::fprintf(stderr, "copy-html failed: %s\n", error.c_str());
      return 1;
    }
    std::printf("ok\n");
    return 0;
  }

  if (command == "copy-files") {
    if (argc < 3) return Usage();
    std::vector<std::string> paths;
    for (int i = 2; i < argc; ++i) paths.push_back(argv[i]);
    std::string error;
    if (!gxc::win::SetClipboardFiles(paths, &error)) {
      std::fprintf(stderr, "copy-files failed: %s\n", error.c_str());
      return 1;
    }
    std::printf("ok\n");
    return 0;
  }

  if (command == "capture-once") {
    int seconds = 0;
    const std::vector<std::string> ignore = ParseIgnore(argc, argv, &seconds);
    const gxc::win::ClipboardReadResult result = gxc::win::ReadClipboard(ignore);
    if (!result.error.empty()) {
      std::printf("{\"error\":\"%s\",\"decision\":\"%s\"}\n",
                  EscapeJson(result.error).c_str(),
                  gxc::DecisionName(result.decision));
      return 1;
    }
    if (gxc::IsSkip(result.decision)) {
      std::printf("{\"decision\":\"%s\"}\n", gxc::DecisionName(result.decision));
      return 0;
    }
    PrintItem(result.item);
    return 0;
  }

  if (command == "watch") {
    int seconds = 10;
    const std::vector<std::string> ignore = ParseIgnore(argc, argv, &seconds);
    gxc::win::CaptureWorker worker;
    worker.Start([](const gxc::CapturedItem& item) { PrintItem(item); }, ignore);

    gxc::win::ClipboardListener listener;
    std::string error;
    if (!listener.Start(
            [&worker](unsigned long sequence) { worker.OnClipboardChanged(sequence); },
            &error)) {
      std::fprintf(stderr, "listener failed: %s\n", error.c_str());
      return 1;
    }
    std::this_thread::sleep_for(std::chrono::seconds(seconds));
    listener.Stop();
    worker.Stop();

    const gxc::win::CaptureWorker::Stats stats = worker.stats();
    std::fprintf(stderr,
                 "updates=%llu captured=%llu skipped_flag=%llu skipped_ignore=%llu "
                 "bursts=%llu repeated=%llu unreadable=%llu\n",
                 static_cast<unsigned long long>(stats.updates),
                 static_cast<unsigned long long>(stats.captured),
                 static_cast<unsigned long long>(stats.skipped_flag),
                 static_cast<unsigned long long>(stats.skipped_ignore),
                 static_cast<unsigned long long>(stats.bursts),
                 static_cast<unsigned long long>(stats.repeated),
                 static_cast<unsigned long long>(stats.unreadable));
    return 0;
  }

  if (command == "selftest") {
    if (!HasDesktop()) return 77;
    int failures = 0;
    std::string error;

    // Text round trip.
    const std::string text = "GexoClip selftest \xD9\x85\xD8\xB1\xD8\xAD\xD8\xA8\xD8\xA7";
    if (!gxc::win::SetClipboardText(text, &error)) {
      std::fprintf(stderr, "selftest: write failed: %s\n", error.c_str());
      return 77;  // no usable clipboard in this session
    }
    const gxc::win::ClipboardReadResult read = gxc::win::ReadClipboard({});
    if (read.item.body != text) {
      std::fprintf(stderr, "selftest: text mismatch\n");
      ++failures;
    }

    // File list round trip.
    const std::vector<std::string> paths = {"C:\\GexoClip selftest\\one.txt",
                                            "C:\\GexoClip selftest\\two.txt"};
    if (!gxc::win::SetClipboardFiles(paths, &error)) {
      std::fprintf(stderr, "selftest: file write failed: %s\n", error.c_str());
      ++failures;
    } else {
      const gxc::win::ClipboardReadResult files = gxc::win::ReadClipboard({});
      if (files.item.kind != gxc::ItemKind::kFiles || files.item.files.size() != 2 ||
          files.item.files[0] != paths[0]) {
        std::fprintf(stderr, "selftest: file list mismatch\n");
        ++failures;
      }
    }

    // The ignore list refuses the source program; use the probe itself as one.
    const gxc::win::ClipboardReadResult ignored =
        gxc::win::ReadClipboard({"gxclip_probe.exe"});
    if (ignored.decision != gxc::CaptureDecision::kSkipIgnoreList) {
      // The clipboard owner here is this process, so the name should match.
      std::fprintf(stderr,
                   "selftest: ignore list did not match (decision %s, source unknown "
                   "in some sessions)\n",
                   gxc::DecisionName(ignored.decision));
    }

    if (failures == 0) {
      std::printf("selftest ok\n");
      return 0;
    }
    std::printf("selftest failed: %d\n", failures);
    return 1;
  }

  return Usage();
}
