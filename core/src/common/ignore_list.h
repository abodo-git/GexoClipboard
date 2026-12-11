#ifndef GXC_COMMON_IGNORE_LIST_H
#define GXC_COMMON_IGNORE_LIST_H

#include <string>
#include <string_view>
#include <vector>

namespace gxc {

// The per-application ignore list. An entry is either an executable name
// ("keepass.exe") or a full path; names match case-insensitively against the
// process that owns the clipboard, paths against its full image path.
class IgnoreList {
 public:
  IgnoreList() = default;
  explicit IgnoreList(std::vector<std::string> entries);

  void Add(std::string_view entry);
  bool Empty() const { return entries_.empty(); }
  const std::vector<std::string>& entries() const { return entries_; }

  bool Matches(std::string_view exe_name, std::string_view full_path) const;

  // Remote desktop and virtual machine consoles forward another machine's
  // clipboard, so anything copied there is captured twice and out of context.
  // They are on the list from the first run; he can remove them.
  static IgnoreList Defaults();

 private:
  std::vector<std::string> entries_;
};

std::string BaseName(std::string_view path);

}  // namespace gxc

#endif  // GXC_COMMON_IGNORE_LIST_H
