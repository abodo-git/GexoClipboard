#ifndef GXC_COMMON_SHA256_H
#define GXC_COMMON_SHA256_H

#include <array>
#include <cstddef>
#include <cstdint>
#include <string>

namespace gxc {

// SHA-256, used as the content identity of a clipboard item. A 32-byte digest
// of the payload goes in a UNIQUE column, so the same copy twice is one row.
std::array<uint8_t, 32> Sha256(const uint8_t* data, size_t size);

using Sha256Digest = std::array<uint8_t, 32>;

Sha256Digest Sha256Of(std::string_view text);
std::string ToHex(const Sha256Digest& digest);

}  // namespace gxc

#endif  // GXC_COMMON_SHA256_H
