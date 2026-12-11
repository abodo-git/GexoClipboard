#ifndef GXC_WIN_CLIPBOARD_WRITER_H
#define GXC_WIN_CLIPBOARD_WRITER_H

#include <string>
#include <vector>

namespace gxc {
namespace win {

// Puts a payload on the clipboard. Returns false and fills error when the
// clipboard cannot be opened; the caller decides what to tell the user.
bool SetClipboardText(const std::string& utf8, std::string* error);

// Writes a fragment as both "HTML Format" and plain text, so rich editors keep
// the formatting and everything else still gets the words.
bool SetClipboardHtml(const std::string& fragment_html, const std::string& source_url,
                      std::string* error);

// Writes a CF_HDROP list, which is what Explorer, mail clients and editors
// expect when files are pasted.
bool SetClipboardFiles(const std::vector<std::string>& paths_utf8, std::string* error);

// The clipboard sequence number right now. Recorded after a write so the
// listener can recognise our own copy (section 6.7).
unsigned long ClipboardSequenceNumber();

}  // namespace win
}  // namespace gxc

#endif  // GXC_WIN_CLIPBOARD_WRITER_H
