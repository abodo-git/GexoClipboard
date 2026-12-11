#ifndef GXC_WIN_CLIPBOARD_FORMATS_H
#define GXC_WIN_CLIPBOARD_FORMATS_H

// Names of the registered clipboard formats this program cares about.
// RegisterClipboardFormatW gives every program the same id for the same name,
// which is how password managers and history tools agree on the flags.

namespace gxc {
namespace win {

// Set by password managers so history tools forget the copy. Section 3.
constexpr wchar_t kExcludeFromMonitor[] =
    L"ExcludeClipboardContentFromMonitorProcessing";
constexpr wchar_t kViewerIgnore[] = L"Clipboard Viewer Ignore";
constexpr wchar_t kCanIncludeInHistory[] = L"CanIncludeInClipboardHistory";
constexpr wchar_t kCanUploadToCloud[] = L"CanUploadToCloudClipboard";

// Payload formats.
constexpr wchar_t kHtmlFormat[] = L"HTML Format";
constexpr wchar_t kUrlW[] = L"UniformResourceLocatorW";

}  // namespace win
}  // namespace gxc

#endif  // GXC_WIN_CLIPBOARD_FORMATS_H
