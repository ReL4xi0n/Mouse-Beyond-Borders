using System.Runtime.InteropServices;
using Mbb.Core.Input;

namespace Mbb.Tray.Hooks;

/// <summary>
/// Global WH_MOUSE_LL / WH_KEYBOARD_LL hooks on a dedicated thread with its own message loop.
/// Every event goes to the <see cref="InputRouter"/>; a true answer swallows it so Windows never sees it.
/// While the phone has control the PC pointer is pinned at <see cref="LockPoint"/> and each move's offset
/// from that point is the delta sent to the phone. Injected events (our own SetCursorPos etc.) are ignored.
/// </summary>
internal sealed class LowLevelHooks : IDisposable
{
    private readonly InputRouter _router;
    private readonly PinnedPointer _pin;
    private readonly Native.HookProc _mouseProc;   // kept in fields so the GC never collects them
    private readonly Native.HookProc _keyboardProc;
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new();
    private nint _mouseHook, _keyboardHook;
    private uint _threadId;

    public LowLevelHooks(InputRouter router, Native.POINT lockPoint)
    {
        _router = router;
        LockPoint = lockPoint;
        _pin = new PinnedPointer(lockPoint.X, lockPoint.Y);
        _mouseProc = MouseProc;
        _keyboardProc = KeyboardProc;
        _thread = new Thread(Run) { IsBackground = true, Name = "mbb-hooks" };
        _thread.Start();
        _ready.Wait();
    }

    public Native.POINT LockPoint { get; }

    private void Run()
    {
        _threadId = Native.GetCurrentThreadId();
        var module = Native.GetModuleHandleW(null);
        _mouseHook = Native.SetWindowsHookExW(Native.WH_MOUSE_LL, _mouseProc, module, 0);
        _keyboardHook = Native.SetWindowsHookExW(Native.WH_KEYBOARD_LL, _keyboardProc, module, 0);
        _ready.Set();
        while (Native.GetMessageW(out _, 0, 0, 0) > 0) { }
        Native.UnhookWindowsHookEx(_mouseHook);
        Native.UnhookWindowsHookEx(_keyboardHook);
    }

    private nint MouseProc(int code, nint wParam, nint lParam)
    {
        if (code < 0) return Native.CallNextHookEx(0, code, wParam, lParam);
        var info = Marshal.PtrToStructure<Native.MSLLHOOKSTRUCT>(lParam);
        if ((info.Flags & Native.LLMHF_INJECTED) != 0) return Native.CallNextHookEx(0, code, wParam, lParam);

        bool swallow;
        try
        {
            swallow = (int)wParam switch
            {
                Native.WM_MOUSEMOVE => HandleMove(info.Pt),
                Native.WM_LBUTTONDOWN => _router.HandleButton(0b00001, true),
                Native.WM_LBUTTONUP => _router.HandleButton(0b00001, false),
                Native.WM_RBUTTONDOWN => _router.HandleButton(0b00010, true),
                Native.WM_RBUTTONUP => _router.HandleButton(0b00010, false),
                Native.WM_MBUTTONDOWN => _router.HandleButton(0b00100, true),
                Native.WM_MBUTTONUP => _router.HandleButton(0b00100, false),
                Native.WM_XBUTTONDOWN => _router.HandleButton(XButtonBit(info.MouseData), true),
                Native.WM_XBUTTONUP => _router.HandleButton(XButtonBit(info.MouseData), false),
                Native.WM_MOUSEWHEEL => _router.HandleWheel((short)(info.MouseData >> 16), horizontal: false),
                Native.WM_MOUSEHWHEEL => _router.HandleWheel((short)(info.MouseData >> 16), horizontal: true),
                _ => false,
            };
        }
        catch (Exception)
        {
            swallow = false; // never let an exception escape into the hook chain
        }
        return swallow ? 1 : Native.CallNextHookEx(0, code, wParam, lParam);
    }

    private bool HandleMove(Native.POINT pt)
    {
        if (_router.Mode == RouterMode.Phone)
        {
            _pin.Pin();
            return _router.HandleMouseMove(pt.X, pt.Y, pt.X - LockPoint.X, pt.Y - LockPoint.Y);
        }

        // PC mode: the hook sees the new position before the cursor moves there.
        Native.GetCursorPos(out var current);
        if (_pin.IsStale(pt.X, pt.Y, current.X, current.Y, Environment.TickCount64)) return true;
        var entered = _router.HandleMouseMove(pt.X, pt.Y, pt.X - current.X, pt.Y - current.Y);
        if (entered) _pin.Pin(); // control may be back before the next move
        return entered;
    }

    private static int XButtonBit(uint mouseData) => (mouseData >> 16) == 1 ? 0b01000 : 0b10000; // back / forward

    private nint KeyboardProc(int code, nint wParam, nint lParam)
    {
        if (code < 0) return Native.CallNextHookEx(0, code, wParam, lParam);
        var info = Marshal.PtrToStructure<Native.KBDLLHOOKSTRUCT>(lParam);
        if ((info.Flags & Native.LLKHF_INJECTED) != 0) return Native.CallNextHookEx(0, code, wParam, lParam);

        bool swallow;
        try
        {
            var extended = (info.Flags & Native.LLKHF_EXTENDED) != 0 && info.ScanCode != 0x36; // RShift is never E0
            var down = (info.Flags & Native.LLKHF_UP) == 0;
            swallow = _router.HandleKey(new ScanCode((ushort)info.ScanCode, extended), down);
        }
        catch (Exception)
        {
            swallow = false;
        }
        return swallow ? 1 : Native.CallNextHookEx(0, code, wParam, lParam);
    }

    public void Dispose()
    {
        if (_threadId != 0) Native.PostThreadMessageW(_threadId, Native.WM_QUIT, 0, 0);
        _thread.Join(TimeSpan.FromSeconds(2));
    }
}
