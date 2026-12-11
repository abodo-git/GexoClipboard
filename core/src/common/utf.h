#ifndef GXC_COMMON_UTF_H
#define GXC_COMMON_UTF_H

#include <cstddef>
#include <cstdint>
#include <string>
#include <string_view>

namespace gxc {

// Decodes UTF-16 code units to UTF-8. Invalid surrogates become U+FFFD rather
// than failing: clipboard data comes from other programs and must never be able
// to crash the capture path.
std::string Utf16ToUtf8(const char16_t* units, size_t count);
std::string Utf16ToUtf8(std::u16string_view text);

// Encodes UTF-8 to UTF-16. Invalid UTF-8 becomes U+FFFD for the same reason.
std::u16string Utf8ToUtf16(std::string_view text);

// Lowercases ASCII only, which is what process names and format names need.
std::string AsciiLower(std::string_view text);

}  // namespace gxc

#endif  // GXC_COMMON_UTF_H
