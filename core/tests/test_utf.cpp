#include "common/utf.h"
#include "test_harness.h"

using namespace gxc;

void RunUtfTests() {
  gxc_test::BeginCase("utf: ascii round trip");
  CHECK_STR_EQ(Utf16ToUtf8(Utf8ToUtf16("hello")), "hello");
  CHECK(Utf8ToUtf16("hello").size() == 5);

  gxc_test::BeginCase("utf: arabic round trip");
  const std::string arabic = "\xD9\x85\xD8\xB1\xD8\xAD\xD8\xA8\xD8\xA7";  // مرحبا
  CHECK_STR_EQ(Utf16ToUtf8(Utf8ToUtf16(arabic)), arabic);
  CHECK(Utf8ToUtf16(arabic).size() == 5);

  gxc_test::BeginCase("utf: mixed arabic and latin");
  const std::string mixed = "GexoClip: \xD9\x85\xD8\xB1\xD8\xAD\xD8\xA8\xD8\xA7 123";
  CHECK_STR_EQ(Utf16ToUtf8(Utf8ToUtf16(mixed)), mixed);

  gxc_test::BeginCase("utf: emoji survives as a surrogate pair");
  const std::string emoji = "\xF0\x9F\x93\x8B";  // clipboard
  const std::u16string units = Utf8ToUtf16(emoji);
  CHECK(units.size() == 2);
  CHECK(units[0] >= 0xD800 && units[0] <= 0xDBFF);
  CHECK(units[1] >= 0xDC00 && units[1] <= 0xDFFF);
  CHECK_STR_EQ(Utf16ToUtf8(units), emoji);

  gxc_test::BeginCase("utf: lone high surrogate becomes U+FFFD");
  const char16_t lone[1] = {0xD83D};
  CHECK_STR_EQ(Utf16ToUtf8(lone, 1), "\xEF\xBF\xBD");

  gxc_test::BeginCase("utf: lone low surrogate becomes U+FFFD");
  const char16_t lone_low[1] = {0xDC8B};
  CHECK_STR_EQ(Utf16ToUtf8(lone_low, 1), "\xEF\xBF\xBD");

  gxc_test::BeginCase("utf: invalid utf-8 does not crash");
  const std::u16string bad = Utf8ToUtf16("\xC3");  // truncated sequence
  CHECK(bad.size() == 1);
  CHECK(bad[0] == 0xFFFD);

  gxc_test::BeginCase("utf: ascii lower leaves non-ascii alone");
  CHECK_STR_EQ(AsciiLower("KeePass.EXE"), "keepass.exe");
  CHECK_STR_EQ(AsciiLower("\xD9\x85\xD8\xB1"), "\xD9\x85\xD8\xB1");
}
