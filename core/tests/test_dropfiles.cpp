#include <cstdint>
#include <string>
#include <vector>

#include "common/dropfiles.h"
#include "common/utf.h"
#include "test_harness.h"

using namespace gxc;

namespace {

void PutU32(std::vector<uint8_t>* out, uint32_t value) {
  out->push_back(static_cast<uint8_t>(value & 0xFF));
  out->push_back(static_cast<uint8_t>((value >> 8) & 0xFF));
  out->push_back(static_cast<uint8_t>((value >> 16) & 0xFF));
  out->push_back(static_cast<uint8_t>((value >> 24) & 0xFF));
}

// Builds a DROPFILES buffer the way Explorer does: 20-byte header with fWide,
// then a double-null terminated UTF-16 list.
std::vector<uint8_t> BuildDropFiles(const std::vector<std::string>& paths,
                                    bool wide = true) {
  std::vector<uint8_t> out;
  PutU32(&out, 20);  // pFiles
  PutU32(&out, 0);   // pt.x
  PutU32(&out, 0);   // pt.y
  PutU32(&out, 0);   // fNC
  PutU32(&out, wide ? 1 : 0);
  if (wide) {
    for (const std::string& path : paths) {
      const std::u16string units = Utf8ToUtf16(path);
      for (char16_t unit : units) {
        out.push_back(static_cast<uint8_t>(unit & 0xFF));
        out.push_back(static_cast<uint8_t>((unit >> 8) & 0xFF));
      }
      out.push_back(0);
      out.push_back(0);
    }
    out.push_back(0);
    out.push_back(0);
  } else {
    for (const std::string& path : paths) {
      out.insert(out.end(), path.begin(), path.end());
      out.push_back(0);
    }
    out.push_back(0);
  }
  return out;
}

}  // namespace

void RunDropFilesTests() {
  gxc_test::BeginCase("dropfiles: one path");
  {
    const auto buffer = BuildDropFiles({"C:\\Users\\abdalla\\report.docx"});
    const DropFilesResult result = ParseDropFiles(buffer.data(), buffer.size());
    CHECK(result.ok);
    CHECK(result.wide);
    CHECK(result.paths.size() == 1);
    CHECK_STR_EQ(result.paths[0], "C:\\Users\\abdalla\\report.docx");
  }

  gxc_test::BeginCase("dropfiles: three paths keep their order");
  {
    const auto buffer = BuildDropFiles(
        {"C:\\a.txt", "D:\\folder with spaces\\b.png", "\\\\server\\share\\c.pdf"});
    const DropFilesResult result = ParseDropFiles(buffer.data(), buffer.size());
    CHECK(result.ok);
    CHECK(result.paths.size() == 3);
    CHECK_STR_EQ(result.paths[1], "D:\\folder with spaces\\b.png");
    CHECK_STR_EQ(result.paths[2], "\\\\server\\share\\c.pdf");
  }

  gxc_test::BeginCase("dropfiles: arabic path survives");
  {
    const std::string arabic = "C:\\\xD9\x85\xD8\xB1\xD8\xAD\xD8\xA8\xD8\xA7.txt";
    const auto buffer = BuildDropFiles({arabic});
    const DropFilesResult result = ParseDropFiles(buffer.data(), buffer.size());
    CHECK(result.ok);
    CHECK(result.paths.size() == 1);
    CHECK_STR_EQ(result.paths[0], arabic);
  }

  gxc_test::BeginCase("dropfiles: narrow list is read");
  {
    const auto buffer = BuildDropFiles({"C:\\narrow.txt"}, false);
    const DropFilesResult result = ParseDropFiles(buffer.data(), buffer.size());
    CHECK(result.ok);
    CHECK(!result.wide);
    CHECK_STR_EQ(result.paths[0], "C:\\narrow.txt");
  }

  gxc_test::BeginCase("dropfiles: cap at max_paths");
  {
    std::vector<std::string> many;
    for (int i = 0; i < 12; ++i) many.push_back("C:\\f" + std::to_string(i) + ".txt");
    const auto buffer = BuildDropFiles(many);
    const DropFilesResult result = ParseDropFiles(buffer.data(), buffer.size(), 5);
    CHECK(result.ok);
    CHECK(result.paths.size() == 5);
    CHECK(result.truncated);
  }

  gxc_test::BeginCase("dropfiles: bad input is refused, not crashed");
  {
    const uint8_t tiny[4] = {1, 0, 0, 0};
    CHECK(!ParseDropFiles(tiny, sizeof tiny).ok);
    CHECK(!ParseDropFiles(nullptr, 0).ok);

    auto bad_offset = BuildDropFiles({"C:\\a.txt"});
    bad_offset[0] = 0xFF;  // pFiles now points far outside the buffer
    bad_offset[1] = 0x00;
    const DropFilesResult result = ParseDropFiles(bad_offset.data(), bad_offset.size());
    CHECK(!result.ok);
    CHECK(!result.error.empty());
  }

  gxc_test::BeginCase("dropfiles: empty list is refused");
  {
    auto empty = BuildDropFiles({});
    const DropFilesResult result = ParseDropFiles(empty.data(), empty.size());
    CHECK(!result.ok);
  }
}
