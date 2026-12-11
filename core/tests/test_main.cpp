#include "test_harness.h"

void RunUtfTests();
void RunSha256Tests();
void RunDropFilesTests();
void RunHtmlFormatTests();
void RunCapturePolicyTests();
void RunIgnoreListTests();
void RunCaptureModelTests();

int main() {
  RunUtfTests();
  RunSha256Tests();
  RunDropFilesTests();
  RunHtmlFormatTests();
  RunCapturePolicyTests();
  RunIgnoreListTests();
  RunCaptureModelTests();
  return gxc_test::Summary();
}
