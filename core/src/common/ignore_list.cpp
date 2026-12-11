#include "common/ignore_list.h"

#include "common/utf.h"

namespace gxc {
namespace {

bool HasSeparator(std::string_view entry) {
  return entry.find('\\') != std::string_view::npos ||
         entry.find('/') != std::string_view::npos;
}

}  // namespace

std::string BaseName(std::string_view path) {
  const size_t cut = path.find_last_of("\\/");
  if (cut == std::string_view::npos) return std::string(path);
  return std::string(path.substr(cut + 1));
}

IgnoreList::IgnoreList(std::vector<std::string> entries) {
  for (const std::string& entry : entries) Add(entry);
}

void IgnoreList::Add(std::string_view entry) {
  std::string trimmed(entry);
  while (!trimmed.empty() && (trimmed.front() == ' ' || trimmed.front() == '\t')) {
    trimmed.erase(trimmed.begin());
  }
  while (!trimmed.empty() && (trimmed.back() == ' ' || trimmed.back() == '\t' ||
                              trimmed.back() == '\r' || trimmed.back() == '\n')) {
    trimmed.pop_back();
  }
  if (trimmed.empty()) return;
  trimmed = AsciiLower(trimmed);
  for (const std::string& existing : entries_) {
    if (existing == trimmed) return;
  }
  entries_.push_back(trimmed);
}

bool IgnoreList::Matches(std::string_view exe_name, std::string_view full_path) const {
  if (entries_.empty()) return false;
  const std::string exe = AsciiLower(BaseName(exe_name));
  const std::string path = AsciiLower(full_path);
  const std::string path_base = AsciiLower(BaseName(full_path));
  for (const std::string& entry : entries_) {
    if (HasSeparator(entry)) {
      if (!path.empty() && path == entry) return true;
      // A path entry also matches on its executable name, so a moved
      // installation keeps being ignored.
      if (!exe.empty() && BaseName(entry) == exe) return true;
    } else {
      if (!exe.empty() && entry == exe) return true;
      if (!path_base.empty() && entry == path_base) return true;
    }
  }
  return false;
}

IgnoreList IgnoreList::Defaults() {
  IgnoreList list;
  // Remote desktop and virtual machine consoles: their clipboard is another
  // machine's, and copying there usually means a password or a one-time code.
  list.Add("mstsc.exe");        // Remote Desktop Connection
  list.Add("vmconnect.exe");    // Hyper-V console
  list.Add("vmware.exe");       // VMware Workstation console
  list.Add("vmrc.exe");         // VMware Remote Console
  list.Add("VirtualBoxVM.exe"); // VirtualBox console
  list.Add("wfica32.exe");      // Citrix Workspace
  return list;
}

}  // namespace gxc
