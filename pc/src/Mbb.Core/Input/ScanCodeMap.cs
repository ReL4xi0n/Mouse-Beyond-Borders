namespace Mbb.Core.Input;

/// <summary>A PC/AT scan code set 1 make code as low-level keyboard hooks report it.</summary>
public readonly record struct ScanCode(ushort Code, bool Extended);

/// <summary>
/// Scan code set 1 → USB HID Keyboard/Keypad usage (HID Usage Tables §10).
/// Physical keys, not characters: the phone's keyboard layout decides what each key types.
/// </summary>
public static class ScanCodeMap
{
    // Modifier bits in the boot report's first byte.
    public const byte LeftCtrl = 0x01, LeftShift = 0x02, LeftAlt = 0x04, LeftGui = 0x08;
    public const byte RightCtrl = 0x10, RightShift = 0x20, RightAlt = 0x40, RightGui = 0x80;

    private static readonly Dictionary<ScanCode, (byte Usage, byte Modifier)> Map = Build();

    /// <summary>Normal keys give a usage and modifier 0; modifier keys give usage 0 and their bit.</summary>
    public static bool TryGetUsage(ScanCode sc, out byte usage, out byte modifierBit)
    {
        if (Map.TryGetValue(sc, out var entry))
        {
            (usage, modifierBit) = entry;
            return true;
        }
        usage = modifierBit = 0;
        return false;
    }

    private static Dictionary<ScanCode, (byte, byte)> Build()
    {
        var m = new Dictionary<ScanCode, (byte, byte)>();
        void Key(int code, int usage, bool ext = false) => m[new ScanCode((ushort)code, ext)] = ((byte)usage, 0);
        void Mod(int code, byte bit, bool ext = false) => m[new ScanCode((ushort)code, ext)] = (0, bit);

        Key(0x01, 0x29);                                          // Esc
        for (var i = 0; i < 9; i++) Key(0x02 + i, 0x1E + i);      // 1..9
        Key(0x0B, 0x27);                                          // 0
        Key(0x0C, 0x2D); Key(0x0D, 0x2E);                          // - =
        Key(0x0E, 0x2A); Key(0x0F, 0x2B);                          // Backspace Tab
        int[] qRow = [0x14, 0x1A, 0x08, 0x15, 0x17, 0x1C, 0x18, 0x0C, 0x12, 0x13, 0x2F, 0x30]; // Q..P [ ]
        for (var i = 0; i < qRow.Length; i++) Key(0x10 + i, qRow[i]);
        Key(0x1C, 0x28);                                          // Enter
        Mod(0x1D, LeftCtrl);
        int[] aRow = [0x04, 0x16, 0x07, 0x09, 0x0A, 0x0B, 0x0D, 0x0E, 0x0F, 0x33, 0x34, 0x35]; // A..L ; ' `
        for (var i = 0; i < aRow.Length; i++) Key(0x1E + i, aRow[i]);
        Mod(0x2A, LeftShift);
        Key(0x2B, 0x31);                                          // \ (ISO: key left of Enter; Linux maps both to KEY_BACKSLASH)
        int[] zRow = [0x1D, 0x1B, 0x06, 0x19, 0x05, 0x11, 0x10, 0x36, 0x37, 0x38]; // Z..M , . /
        for (var i = 0; i < zRow.Length; i++) Key(0x2C + i, zRow[i]);
        Mod(0x36, RightShift);
        Key(0x37, 0x55);                                          // Keypad *
        Mod(0x38, LeftAlt);
        Key(0x39, 0x2C); Key(0x3A, 0x39);                          // Space CapsLock
        for (var i = 0; i < 10; i++) Key(0x3B + i, 0x3A + i);     // F1..F10
        Key(0x45, 0x48);                                          // Pause (hooks report it as 0x45, not extended)
        Key(0x46, 0x47);                                          // Scroll Lock
        int[] keypad = [0x5F, 0x60, 0x61, 0x56, 0x5C, 0x5D, 0x5E, 0x57, 0x59, 0x5A, 0x5B, 0x62, 0x63]; // KP7 8 9 - 4 5 6 + 1 2 3 0 .
        for (var i = 0; i < keypad.Length; i++) Key(0x47 + i, keypad[i]);
        Key(0x56, 0x64);                                          // ISO <> key
        Key(0x57, 0x44); Key(0x58, 0x45);                          // F11 F12
        Key(0x70, 0x88); Key(0x73, 0x87); Key(0x79, 0x8A); Key(0x7B, 0x8B); Key(0x7D, 0x89); // JIS keys

        // E0-prefixed (extended)
        Key(0x1C, 0x58, ext: true);                               // Keypad Enter
        Mod(0x1D, RightCtrl, ext: true);
        Key(0x20, 0x7F, ext: true);                               // Mute
        Key(0x2E, 0x81, ext: true);                               // Volume Down
        Key(0x30, 0x80, ext: true);                               // Volume Up
        Key(0x35, 0x54, ext: true);                               // Keypad /
        Key(0x37, 0x46, ext: true);                               // Print Screen
        Mod(0x38, RightAlt, ext: true);                           // AltGr
        Key(0x45, 0x53, ext: true);                               // Num Lock
        Key(0x47, 0x4A, ext: true); Key(0x48, 0x52, ext: true); Key(0x49, 0x4B, ext: true); // Home Up PgUp
        Key(0x4B, 0x50, ext: true); Key(0x4D, 0x4F, ext: true);   // Left Right
        Key(0x4F, 0x4D, ext: true); Key(0x50, 0x51, ext: true); Key(0x51, 0x4E, ext: true); // End Down PgDn
        Key(0x52, 0x49, ext: true); Key(0x53, 0x4C, ext: true);   // Insert Delete
        Mod(0x5B, LeftGui, ext: true);
        Mod(0x5C, RightGui, ext: true);
        Key(0x5D, 0x65, ext: true);                               // Menu
        return m;
    }
}
