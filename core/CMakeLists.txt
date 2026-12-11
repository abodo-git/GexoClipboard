cmake_minimum_required(VERSION 3.16)
project(gexoclip_core CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_EXTENSIONS OFF)

if(MSVC)
  add_compile_options(/W4 /utf-8)
  add_compile_definitions(_CRT_SECURE_NO_WARNINGS NOMINMAX WIN32_LEAN_AND_MEAN)
else()
  add_compile_options(-Wall -Wextra)
endif()

# Portable logic: parsing, policy, hashing, capping. Builds and tests anywhere.
add_library(gxclip_common STATIC
  src/common/capture_model.cpp
  src/common/capture_policy.cpp
  src/common/dropfiles.cpp
  src/common/html_format.cpp
  src/common/ignore_list.cpp
  src/common/sha256.cpp
  src/common/utf.cpp
)
target_include_directories(gxclip_common PUBLIC ${CMAKE_CURRENT_SOURCE_DIR}/src)

add_executable(gxclip_tests
  tests/test_main.cpp
  tests/test_utf.cpp
  tests/test_sha256.cpp
  tests/test_dropfiles.cpp
  tests/test_html_format.cpp
  tests/test_capture_policy.cpp
  tests/test_capture_model.cpp
)
target_link_libraries(gxclip_tests PRIVATE gxclip_common)

enable_testing()
add_test(NAME gxclip_tests COMMAND gxclip_tests)

# Windows layer: the clipboard itself. Only built on Windows.
if(WIN32)
  add_library(gxclip_win STATIC
    src/win/capture_worker.cpp
    src/win/clipboard_listener.cpp
    src/win/clipboard_reader.cpp
    src/win/clipboard_writer.cpp
  )
  target_link_libraries(gxclip_win PUBLIC gxclip_common user32)
  target_compile_definitions(gxclip_win PUBLIC _WIN32_WINNT=0x0601)

  add_executable(gxclip_probe tools/gxclip_probe.cpp)
  target_link_libraries(gxclip_probe PRIVATE gxclip_win)

  add_test(NAME gxclip_probe_selftest COMMAND gxclip_probe selftest)
  set_tests_properties(gxclip_probe_selftest PROPERTIES
    SKIP_RETURN_CODE 77)  # 77: no interactive desktop, skipped rather than failed
endif()
