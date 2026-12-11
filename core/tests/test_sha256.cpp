#include "common/sha256.h"
#include "test_harness.h"

using namespace gxc;

void RunSha256Tests() {
  gxc_test::BeginCase("sha256: empty input");
  CHECK_STR_EQ(ToHex(Sha256Of("")),
               "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855");

  gxc_test::BeginCase("sha256: abc");
  CHECK_STR_EQ(ToHex(Sha256Of("abc")),
               "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad");

  gxc_test::BeginCase("sha256: two-block message");
  CHECK_STR_EQ(
      ToHex(Sha256Of(
          "abcdbcdecdefdefgefghfghighijhijkijkljklmklmnlmnomnopnopq")),
      "248d6a61d20638b8e5c026930c3e6039a33ce45964ff2167f6ecedd419db06c1");

  gxc_test::BeginCase("sha256: one million a");
  const std::string million(1000000, 'a');
  CHECK_STR_EQ(ToHex(Sha256Of(million)),
               "cdc76e5c9914fb9281a1c7e284d73e67f1809a48a497200e046d39ccc7112cd0");

  gxc_test::BeginCase("sha256: block boundaries give distinct digests");
  // 55 is the longest input that fits with padding in one block; 56, 63, 64
  // and 65 exercise the two-block padding path and the block rollover.
  const size_t lengths[] = {1, 55, 56, 63, 64, 65, 119, 120};
  for (size_t a = 0; a < 8; ++a) {
    for (size_t b = a + 1; b < 8; ++b) {
      CHECK(Sha256Of(std::string(lengths[a], 'x')) !=
            Sha256Of(std::string(lengths[b], 'x')));
    }
  }
}
