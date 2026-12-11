using System.Buffers.Binary;
using System.Text;

namespace GexoClipboard.Core;

public sealed record DropFilesResult(
    bool Ok,
    bool Wide,
    IReadOnlyList<string> Paths,
    bool Truncated,
    string? Error);

/// <summary>
/// Parses a <c>CF_HDROP</c> buffer: a <c>DROPFILES</c> header followed by a
/// double-null-terminated list of paths.
/// </summary>
/// <remarks>
/// The header is 20 bytes: DWORD pFiles (offset of the list from the start of the
/// buffer), POINT pt (8 bytes), BOOL fNC (4 bytes), BOOL fWide (4 bytes).
/// </remarks>
public static class DropFiles
{
    private const int HeaderSize = 20;

    public static DropFilesResult Parse(ReadOnlySpan<byte> data, int maxPaths = CaptureLimits.MaxPaths)
    {
        if (data.Length < HeaderSize)
        {
            return new DropFilesResult(false, false, Array.Empty<string>(), false,
                "buffer smaller than the DROPFILES header");
        }

        uint listOffset = BinaryPrimitives.ReadUInt32LittleEndian(data);
        uint wideFlag = BinaryPrimitives.ReadUInt32LittleEndian(data[16..]);
        if (listOffset < HeaderSize || listOffset >= data.Length)
        {
            return new DropFilesResult(false, false, Array.Empty<string>(), false,
                "file list offset outside the buffer");
        }

        bool wide = wideFlag != 0;
        var list = data[(int)listOffset..];
        var paths = new List<string>();
        bool truncated = false;

        if (wide)
        {
            int units = list.Length / 2;
            int start = 0;
            for (int i = 0; i < units; i++)
            {
                char c = (char)(list[i * 2] | (list[i * 2 + 1] << 8));
                if (c != '\0') continue;
                if (i == start) break;  // the list ends with an empty string
                if (paths.Count >= maxPaths)
                {
                    truncated = true;
                    break;
                }
                var slice = list.Slice(start * 2, (i - start) * 2);
                paths.Add(Encoding.Unicode.GetString(slice));
                start = i + 1;
            }
        }
        else
        {
            // ANSI lists are rare: Explorer always sets fWide. Bytes are read as
            // Latin-1 so the parse cannot fail; the Windows layer re-reads a narrow
            // list through the system code page when it needs the real characters.
            int start = 0;
            for (int i = 0; i < list.Length; i++)
            {
                if (list[i] != 0) continue;
                if (i == start) break;
                if (paths.Count >= maxPaths)
                {
                    truncated = true;
                    break;
                }
                paths.Add(Encoding.Latin1.GetString(list[start..i]));
                start = i + 1;
            }
        }

        if (paths.Count == 0)
        {
            return new DropFilesResult(false, wide, paths, truncated, "no paths in the list");
        }

        return new DropFilesResult(true, wide, paths, truncated, null);
    }
}
