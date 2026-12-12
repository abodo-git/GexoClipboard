using System.Globalization;
using System.Text;

namespace GexoClipboard.Platform;

[Flags]
public enum HotkeyModifiers : uint
{
    None = 0,
    Alt = 0x0001,
    Control = 0x0002,
    Shift = 0x0004,
    Win = 0x0008,
    NoRepeat = 0x4000,
}

/// <summary>
/// A key combination, and the text form he types in settings ("Ctrl+Shift+Alt+V").
/// Section 9.2 of the plan: the default is Ctrl+Shift+Alt+V because every easier
/// combination is already spoken for.
/// </summary>
public sealed record HotkeyBinding(HotkeyModifiers Modifiers, uint VirtualKey)
{
    public static HotkeyBinding Default { get; } = new(
        HotkeyModifiers.Control | HotkeyModifiers.Shift | HotkeyModifiers.Alt,
        VirtualKeys.V);

    public string Describe()
    {
        var text = new StringBuilder();
        if (Modifiers.HasFlag(HotkeyModifiers.Control)) text.Append("Ctrl+");
        if (Modifiers.HasFlag(HotkeyModifiers.Shift)) text.Append("Shift+");
        if (Modifiers.HasFlag(HotkeyModifiers.Alt)) text.Append("Alt+");
        if (Modifiers.HasFlag(HotkeyModifiers.Win)) text.Append("Win+");
        text.Append(KeyName(VirtualKey));
        return text.ToString();
    }

    public override string ToString() => Describe();

    /// <summary>Parses "Ctrl+Shift+Alt+V", case-insensitively, in any modifier order.</summary>
    public static bool TryParse(string? text, out HotkeyBinding binding, out string? error)
    {
        binding = Default;
        error = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "a combination is required";
            return false;
        }

        var modifiers = HotkeyModifiers.None;
        uint key = 0;
        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            error = "a combination is required";
            return false;
        }

        foreach (var part in parts)
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl":
                case "control":
                    modifiers |= HotkeyModifiers.Control;
                    break;
                case "shift":
                    modifiers |= HotkeyModifiers.Shift;
                    break;
                case "alt":
                    modifiers |= HotkeyModifiers.Alt;
                    break;
                case "win":
                case "windows":
                    modifiers |= HotkeyModifiers.Win;
                    break;
                default:
                    if (key != 0)
                    {
                        error = "only one key can be in a combination";
                        return false;
                    }
                    if (!VirtualKeys.TryParse(part, out key))
                    {
                        error = $"'{part}' is not a key this understands";
                        return false;
                    }
                    break;
            }
        }

        if (key == 0)
        {
            error = "the combination needs a key, not just modifiers";
            return false;
        }
        if (modifiers == HotkeyModifiers.None)
        {
            error = "the combination needs Ctrl, Alt, Shift or Win";
            return false;
        }

        binding = new HotkeyBinding(modifiers | HotkeyModifiers.NoRepeat, key);
        return true;
    }

    private static string KeyName(uint key)
    {
        if (key >= VirtualKeys.A && key <= VirtualKeys.Z)
        {
            return ((char)('A' + (key - VirtualKeys.A))).ToString(CultureInfo.InvariantCulture);
        }
        if (key >= VirtualKeys.D0 && key <= VirtualKeys.D9)
        {
            return ((char)('0' + (key - VirtualKeys.D0))).ToString(CultureInfo.InvariantCulture);
        }
        if (key >= VirtualKeys.F1 && key <= VirtualKeys.F24)
        {
            return "F" + (key - VirtualKeys.F1 + 1).ToString(CultureInfo.InvariantCulture);
        }
        return key switch
        {
            VirtualKeys.Space => "Space",
            VirtualKeys.Enter => "Enter",
            VirtualKeys.Tab => "Tab",
            VirtualKeys.Oem3 => "`",
            _ => "0x" + key.ToString("X2", CultureInfo.InvariantCulture),
        };
    }
}

public static class VirtualKeys
{
    public const uint Space = 0x20;
    public const uint Enter = 0x0D;
    public const uint Tab = 0x09;
    public const uint D0 = 0x30;
    public const uint D9 = 0x39;
    public const uint A = 0x41;
    public const uint Z = 0x5A;
    public const uint F1 = 0x70;
    public const uint F24 = 0x87;
    public const uint Oem3 = 0xC0;
    public const uint V = 0x56;

    public static bool TryParse(string text, out uint key)
    {
        key = 0;
        if (text.Length == 1)
        {
            char c = char.ToUpperInvariant(text[0]);
            if (c is >= 'A' and <= 'Z') { key = A + (uint)(c - 'A'); return true; }
            if (c is >= '0' and <= '9') { key = D0 + (uint)(c - '0'); return true; }
            if (c == '`') { key = Oem3; return true; }
            return false;
        }

        if (text.Equals("space", StringComparison.OrdinalIgnoreCase)) { key = Space; return true; }
        if (text.Equals("enter", StringComparison.OrdinalIgnoreCase)) { key = Enter; return true; }
        if (text.Equals("tab", StringComparison.OrdinalIgnoreCase)) { key = Tab; return true; }
        if (text.Length is >= 2 and <= 3 && (text[0] is 'f' or 'F') &&
            int.TryParse(text[1..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) &&
            number is >= 1 and <= 24)
        {
            key = F1 + (uint)(number - 1);
            return true;
        }
        return false;
    }
}
