#ifndef GXC_TESTS_TEST_HARNESS_H
#define GXC_TESTS_TEST_HARNESS_H

// A tiny test harness. No external dependency, so the same binary builds with
// MSVC in CI and with g++ on Linux.
#include <cstdio>
#include <string>

namespace gxc_test {

inline int& Checks() {
  static int checks = 0;
  return checks;
}

inline int& Failures() {
  static int failures = 0;
  return failures;
}

inline const char*& CurrentCase() {
  static const char* name = "";
  return name;
}

inline void BeginCase(const char* name) { CurrentCase() = name; }

inline void Report(bool ok, const char* expr, const char* file, int line) {
  ++Checks();
  if (!ok) {
    ++Failures();
    std::printf("FAIL  %s\n      %s:%d  %s\n", CurrentCase(), file, line, expr);
  }
}

inline int Summary() {
  std::printf("\n%d checks, %d failures\n", Checks(), Failures());
  return Failures() == 0 ? 0 : 1;
}

}  // namespace gxc_test

#define CHECK(expr) \
  ::gxc_test::Report(static_cast<bool>(expr), #expr, __FILE__, __LINE__)

#define CHECK_EQ(a, b)                                                      \
  do {                                                                      \
    const auto& check_a = (a);                                              \
    const auto& check_b = (b);                                              \
    ::gxc_test::Report(check_a == check_b, #a " == " #b, __FILE__, __LINE__); \
  } while (0)

#define CHECK_STR_EQ(a, b)                                                   \
  do {                                                                       \
    const std::string check_a = (a);                                          \
    const std::string check_b = (b);                                          \
    const bool ok = check_a == check_b;                                       \
    ::gxc_test::Report(ok, #a " == " #b, __FILE__, __LINE__);                 \
    if (!ok) {                                                                \
      std::printf("      got:      \"%s\"\n      expected: \"%s\"\n",         \
                  check_a.c_str(), check_b.c_str());                          \
    }                                                                         \
  } while (0)

#endif  // GXC_TESTS_TEST_HARNESS_H
