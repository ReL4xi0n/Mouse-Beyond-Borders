namespace Mbb.Tray.Hooks;

/// <summary>
/// Hides the PC pointer while the phone has control by swapping every system cursor for a blank one.
/// Restore() reloads the user's cursor scheme; it runs on exit, on crashes and at the next start,
/// so a crash can never leave the PC with an invisible pointer for long.
/// </summary>
internal static class CursorHider
{
    // OCR_NORMAL, IBEAM, WAIT, CROSS, UP, SIZENWSE, SIZENESW, SIZEWE, SIZENS, SIZEALL, NO, HAND, APPSTARTING, HELP
    private static readonly uint[] CursorIds =
        [32512, 32513, 32514, 32515, 32516, 32642, 32643, 32644, 32645, 32646, 32648, 32649, 32650, 32651];

    private static bool _hidden;

    public static void Hide()
    {
        if (_hidden) return;
        var and = Enumerable.Repeat((byte)0xFF, 32 * 32 / 8).ToArray(); // transparent
        var xor = new byte[32 * 32 / 8];
        foreach (var id in CursorIds)
        {
            // SetSystemCursor takes ownership of (and destroys) the cursor, so each id needs its own.
            var blank = Native.CreateCursor(0, 0, 0, 32, 32, and, xor);
            if (blank != 0) Native.SetSystemCursor(blank, id);
        }
        _hidden = true;
    }

    public static void Restore()
    {
        Native.SystemParametersInfo(Native.SPI_SETCURSORS, 0, 0, 0);
        _hidden = false;
    }
}
