#include <string>
#include <vector>

#include "common/capture_policy.h"
#include "common/ignore_list.h"
#include "test_harness.h"

using namespace gxc;

namespace {

ClipboardFacts CleanFacts() {
  ClipboardFacts facts;
  facts.source_exe = "notepad.exe";
  return facts;
}

}  // namespace

// The exclusion matrix from section 3 of the plan. Every combination of the
// four formats, and each value of the two DWORD formats, must produce the
// decision the plan promises. This is the test that keeps passwords out of the
// database, so it is exhaustive rather than representative.
void RunCapturePolicyTests() {
  const std::vector<std::string> no_list;

  gxc_test::BeginCase("policy: a plain copy is captured");
  CHECK(DecideCapture(CleanFacts(), no_list) == CaptureDecision::kCapture);
  CHECK(!IsSkip(DecideCapture(CleanFacts(), no_list)));

  gxc_test::BeginCase("policy: ExcludeClipboardContentFromMonitorProcessing skips");
  {
    ClipboardFacts facts = CleanFacts();
    facts.has_exclude_from_monitor = true;
    const CaptureDecision decision = DecideCapture(facts, no_list);
    CHECK(decision == CaptureDecision::kSkipExcludeFlag);
    CHECK(IsSkip(decision));
    CHECK_STR_EQ(DecisionName(decision), "skip_exclude_flag");
  }

  gxc_test::BeginCase("policy: Clipboard Viewer Ignore skips");
  {
    ClipboardFacts facts = CleanFacts();
    facts.has_viewer_ignore = true;
    CHECK(DecideCapture(facts, no_list) == CaptureDecision::kSkipViewerIgnore);
  }

  gxc_test::BeginCase("policy: CanIncludeInClipboardHistory = 0 skips, = 1 captures");
  {
    ClipboardFacts facts = CleanFacts();
    facts.can_include_in_history = 0;
    CHECK(DecideCapture(facts, no_list) == CaptureDecision::kSkipHistoryFlag);
    facts.can_include_in_history = 1;
    CHECK(DecideCapture(facts, no_list) == CaptureDecision::kCapture);
    facts.can_include_in_history = 2;  // not a documented value: treat as allow
    CHECK(DecideCapture(facts, no_list) == CaptureDecision::kCapture);
  }

  gxc_test::BeginCase("policy: CanUploadToCloudClipboard = 0 skips, = 1 captures");
  {
    ClipboardFacts facts = CleanFacts();
    facts.can_upload_to_cloud = 0;
    CHECK(DecideCapture(facts, no_list) == CaptureDecision::kSkipCloudFlag);
    facts.can_upload_to_cloud = 1;
    CHECK(DecideCapture(facts, no_list) == CaptureDecision::kCapture);
  }

  gxc_test::BeginCase("policy: each flag alone skips, whichever order they arrive in");
  {
    for (int mask = 1; mask < 16; ++mask) {
      ClipboardFacts facts = CleanFacts();
      facts.has_exclude_from_monitor = (mask & 1) != 0;
      facts.has_viewer_ignore = (mask & 2) != 0;
      if (mask & 4) facts.can_include_in_history = 0;
      if (mask & 8) facts.can_upload_to_cloud = 0;
      CHECK(IsSkip(DecideCapture(facts, no_list)));
    }
  }

  gxc_test::BeginCase("policy: explicit allow on both DWORDs captures");
  {
    ClipboardFacts facts = CleanFacts();
    facts.can_include_in_history = 1;
    facts.can_upload_to_cloud = 1;
    CHECK(DecideCapture(facts, no_list) == CaptureDecision::kCapture);
  }

  gxc_test::BeginCase("policy: the flag wins over an unknown source program");
  {
    ClipboardFacts facts;
    facts.has_exclude_from_monitor = true;  // no source_exe at all
    CHECK(DecideCapture(facts, no_list) == CaptureDecision::kSkipExcludeFlag);
  }

  gxc_test::BeginCase("policy: ignore list matches the source program");
  {
    const std::vector<std::string> list = {"keepass.exe", "C:\\Tools\\Bank.exe"};
    ClipboardFacts facts = CleanFacts();
    facts.source_exe = "KeePass.exe";
    CHECK(DecideCapture(facts, list) == CaptureDecision::kSkipIgnoreList);

    facts.source_exe = "notepad.exe";
    CHECK(DecideCapture(facts, list) == CaptureDecision::kCapture);

    ClipboardFacts by_path = CleanFacts();
    by_path.source_exe = "bank.exe";
    by_path.source_path = "C:\\Tools\\Bank.exe";
    CHECK(DecideCapture(by_path, list) == CaptureDecision::kSkipIgnoreList);
  }

  gxc_test::BeginCase("policy: an ignore-listed program with a flag reports the flag");
  {
    // Both apply; the flag is the more specific reason and must be reported.
    const std::vector<std::string> list = {"keepass.exe"};
    ClipboardFacts facts = CleanFacts();
    facts.source_exe = "keepass.exe";
    facts.has_viewer_ignore = true;
    CHECK(DecideCapture(facts, list) == CaptureDecision::kSkipViewerIgnore);
  }

  gxc_test::BeginCase("policy: every decision has a name");
  {
    CHECK_STR_EQ(DecisionName(CaptureDecision::kCapture), "capture");
    CHECK_STR_EQ(DecisionName(CaptureDecision::kSkipViewerIgnore), "skip_viewer_ignore");
    CHECK_STR_EQ(DecisionName(CaptureDecision::kSkipHistoryFlag), "skip_history_flag");
    CHECK_STR_EQ(DecisionName(CaptureDecision::kSkipCloudFlag), "skip_cloud_flag");
    CHECK_STR_EQ(DecisionName(CaptureDecision::kSkipIgnoreList), "skip_ignore_list");
  }
}

void RunIgnoreListTests() {
  gxc_test::BeginCase("ignore: defaults cover remote and virtual machine consoles");
  {
    const IgnoreList list = IgnoreList::Defaults();
    CHECK(list.Matches("mstsc.exe", ""));
    CHECK(list.Matches("MSTSC.EXE", ""));
    CHECK(list.Matches("vmconnect.exe", ""));
    CHECK(list.Matches("VirtualBoxVM.exe", ""));
    CHECK(list.Matches("", "C:\\Program Files\\Oracle\\VirtualBox\\VirtualBoxVM.exe"));
    CHECK(!list.Matches("notepad.exe", "C:\\Windows\\notepad.exe"));
  }

  gxc_test::BeginCase("ignore: names match case-insensitively on the base name");
  {
    IgnoreList list;
    list.Add("KeePass.EXE");
    CHECK(list.Matches("keepass.exe", "C:\\Program Files\\KeePass Password Safe\\KeePass.exe"));
    CHECK(!list.Matches("keepassxc.exe", ""));
  }

  gxc_test::BeginCase("ignore: a full path entry matches the path and its name");
  {
    IgnoreList list;
    list.Add("C:\\Tools\\Secret\\vault.exe");
    CHECK(list.Matches("vault.exe", "C:\\Tools\\Secret\\vault.exe"));
    CHECK(list.Matches("vault.exe", "D:\\Moved\\vault.exe"));
    CHECK(!list.Matches("other.exe", "C:\\Tools\\Secret\\other.exe"));
  }

  gxc_test::BeginCase("ignore: entries are trimmed and de-duplicated");
  {
    IgnoreList list;
    list.Add("  keepass.exe \r\n");
    list.Add("KEEPASS.EXE");
    list.Add("");
    CHECK(list.entries().size() == 1);
    CHECK_STR_EQ(list.entries()[0], "keepass.exe");
  }

  gxc_test::BeginCase("ignore: an empty list matches nothing");
  {
    IgnoreList list;
    CHECK(list.Empty());
    CHECK(!list.Matches("keepass.exe", "C:\\keepass.exe"));
  }
}
