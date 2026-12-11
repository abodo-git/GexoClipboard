#include <string>
#include <vector>

#include "common/capture_model.h"
#include "test_harness.h"

using namespace gxc;

void RunCaptureModelTests() {
  gxc_test::BeginCase("model: kind names round trip");
  {
    for (ItemKind kind : {ItemKind::kText, ItemKind::kFiles, ItemKind::kHtml,
                          ItemKind::kUrl, ItemKind::kImage}) {
      ItemKind parsed = ItemKind::kText;
      CHECK(ParseItemKind(ItemKindName(kind), &parsed));
      CHECK(parsed == kind);
    }
    ItemKind ignored;
    CHECK(!ParseItemKind("nonsense", &ignored));
  }

  gxc_test::BeginCase("model: text over the cap is truncated on a character boundary");
  {
    CapturedItem item;
    item.kind = ItemKind::kText;
    // 1 MB of two-byte characters, so the cut lands mid-character.
    const std::string unit = "\xD9\x85";  // م
    item.body.reserve(kMaxTextBytes + 4);
    while (item.body.size() < kMaxTextBytes + 2) item.body += unit;
    const size_t original = item.body.size();
    CHECK(ApplyCaps(&item));
    CHECK(item.truncated);
    CHECK(item.body.size() <= kMaxTextBytes);
    CHECK(item.body.size() % 2 == 0);  // no half character left behind
    CHECK(item.size_bytes == original);
  }

  gxc_test::BeginCase("model: text under the cap is untouched");
  {
    CapturedItem item;
    item.kind = ItemKind::kText;
    item.body = "short";
    CHECK(!ApplyCaps(&item));
    CHECK(!item.truncated);
    CHECK_STR_EQ(item.body, "short");
    CHECK(item.size_bytes == 5);
  }

  gxc_test::BeginCase("model: file lists are capped at 1000 paths");
  {
    CapturedItem item;
    item.kind = ItemKind::kFiles;
    for (int i = 0; i < 1200; ++i) item.files.push_back("C:\\f" + std::to_string(i));
    CHECK(ApplyCaps(&item));
    CHECK(item.files.size() == kMaxPaths);
    CHECK(item.truncated);
  }

  gxc_test::BeginCase("model: preview collapses whitespace and cuts at 500");
  {
    CHECK_STR_EQ(BuildPreview(ItemKind::kText, "one\n\ntwo\t three  ", {}),
                 "one two three");
    const std::string long_line(2000, 'a');
    CHECK(BuildPreview(ItemKind::kText, long_line, {}).size() == kPreviewChars);

    CHECK_STR_EQ(BuildPreview(ItemKind::kFiles, "", {"C:\\a.txt"}), "C:\\a.txt");
    CHECK_STR_EQ(BuildPreview(ItemKind::kFiles, "", {"C:\\a.txt", "C:\\b.txt"}),
                 "C:\\a.txt (+1 more)");
    CHECK_STR_EQ(BuildPreview(ItemKind::kFiles, "", {}), "");
  }

  gxc_test::BeginCase("model: preview keeps arabic intact at the cut");
  {
    const std::string arabic(600, 0);  // placeholder, replaced below
    std::string text;
    for (int i = 0; i < 600; ++i) text += "\xD9\x85";
    const std::string preview = BuildPreview(ItemKind::kText, text, {});
    CHECK(preview.size() == kPreviewChars);
    CHECK(preview.size() % 2 == 0);
    (void)arabic;
  }

  gxc_test::BeginCase("model: hash is stable, kind sensitive, and content sensitive");
  {
    CapturedItem a;
    a.kind = ItemKind::kText;
    a.body = "hello";
    CapturedItem b = a;
    CHECK(ItemHash(a) == ItemHash(b));

    CapturedItem c = a;
    c.kind = ItemKind::kUrl;
    CHECK(ItemHash(a) != ItemHash(c));

    CapturedItem d = a;
    d.body = "hello ";
    CHECK(ItemHash(a) != ItemHash(d));
  }

  gxc_test::BeginCase("model: file hash covers the whole list in order");
  {
    CapturedItem a;
    a.kind = ItemKind::kFiles;
    a.files = {"C:\\a.txt", "C:\\b.txt"};
    CapturedItem b = a;
    CHECK(ItemHash(a) == ItemHash(b));
    b.files = {"C:\\b.txt", "C:\\a.txt"};
    CHECK(ItemHash(a) != ItemHash(b));
  }

  gxc_test::BeginCase("model: duplicate decision");
  {
    CHECK(DecideDuplicate(false, 10000, 0) == DuplicateAction::kInsert);
    CHECK(DecideDuplicate(true, 10000, 9000) == DuplicateAction::kIgnoreBurst);
    CHECK(DecideDuplicate(true, 10000, 6000) == DuplicateAction::kTouch);
    CHECK(DecideDuplicate(true, 10000, 7000) == DuplicateAction::kTouch);
    CHECK(DecideDuplicate(true, 10000, 0) == DuplicateAction::kTouch);
  }
}
