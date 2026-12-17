using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Mbb.Core.Input;
using Mbb.Core.Link;
using Mbb.Core.Video;

namespace Mbb.Tray;

/// <summary>
/// The phone's screen, live, and a way to use it: the phone's cursor follows the pointer over the picture, clicks and
/// the wheel go to the phone, and after a click the keyboard does too, until something else is clicked.
/// The phone records only while this is being looked at.
/// </summary>
internal sealed class PhoneScreen : FrameworkElement
{
    private const int LongestSide = 1600, BitRate = 6_000_000;

    private readonly DispatcherTimer _again = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DispatcherTimer _slow = new() { Interval = TimeSpan.FromSeconds(3) };
    private IPhoneLink? _link;
    private ScreenControl? _control;
    private ScreenClient? _client;
    private WriteableBitmap? _picture;
    private string _note = "";
    private int _drawing; // 1 while a picture is on its way to this thread

    public PhoneScreen()
    {
        Focusable = true;
        FocusVisualStyle = null; // the frame shows it
        ClipToBounds = true;
        AutomationProperties.SetName(this, "Telefonun ekranı");
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.Linear);
        _again.Tick += (_, _) => { _again.Stop(); Open(); };
        _slow.Tick += (_, _) =>
        {
            _slow.Stop();
            if (_picture is null) Say("Görüntü gelmedi. Telefonun ekranı kapalıysa buraya tıklayın.");
        };
        Loaded += (_, _) => ComponentDispatcher.ThreadPreprocessMessage += OnMessage;
        Unloaded += (_, _) => ComponentDispatcher.ThreadPreprocessMessage -= OnMessage;
    }

    /// <summary>Shows the screen of the phone at the other end of <paramref name="link"/>, or none.</summary>
    public void Show(IPhoneLink? link, string note)
    {
        if (ReferenceEquals(link, _link))
        {
            if (link is null) Say(note);
            return;
        }
        Close();
        _link = link;
        _control = link is null ? null : new ScreenControl(link, crossed: () => ((App)Application.Current).MouseOnPhone);
        if (link is null) Say(note);
        else Open();
    }

    private void Open()
    {
        if (_link is null) return;
        Say("Telefonun ekranı açılıyor…");
        var client = new ScreenClient(App.ScreenPort, LongestSide, BitRate);
        client.FrameReady += () =>
        {
            if (Interlocked.Exchange(ref _drawing, 1) == 0)
                Dispatcher.BeginInvoke(DispatcherPriority.Render, () => Draw(client));
        };
        client.Ended += why => Dispatcher.BeginInvoke(() =>
        {
            if (_client != client) return;
            System.Diagnostics.Trace.WriteLine($"phone screen: {why}");
            Stop();
            Say("Görüntü kesildi, yeniden deneniyor…");
            _again.Start();
        });
        _client = client;
        _slow.Start();
        client.Start();
    }

    private void Stop()
    {
        _again.Stop();
        _slow.Stop();
        _client?.Dispose();
        _client = null;
        _picture = null;
    }

    private void Close()
    {
        Stop();
        _control?.Release();
        _control = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    private void Draw(ScreenClient client)
    {
        Interlocked.Exchange(ref _drawing, 0); // first, so a picture that comes meanwhile is not missed
        if (_client != client) return;
        client.Take(frame =>
        {
            if (_picture is null || _picture.PixelWidth != frame.Width || _picture.PixelHeight != frame.Height)
            {
                _picture = new WriteableBitmap(frame.Width, frame.Height, 96, 96, PixelFormats.Bgr32, null);
                InvalidateVisual();
            }
            _picture.WritePixels(new Int32Rect(0, 0, frame.Width, frame.Height), frame.Bgra, frame.Width * 4, 0);
        });
    }

    private void Say(string note)
    {
        _note = note;
        InvalidateVisual();
    }

    // Without a peer screen readers do not know it is there.
    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    // Never asks for room: it fills what the window leaves.
    protected override Size MeasureOverride(Size available) => new(0, 0);

    /// <summary>The picture as large as fits, in the middle.</summary>
    private Rect PictureRect()
    {
        if (_picture is null) return new Rect(RenderSize);
        var scale = Math.Min(ActualWidth / _picture.PixelWidth, ActualHeight / _picture.PixelHeight);
        var (w, h) = (_picture.PixelWidth * scale, _picture.PixelHeight * scale);
        return new Rect((ActualWidth - w) / 2, (ActualHeight - h) / 2, w, h);
    }

    protected override void OnRender(DrawingContext dc)
    {
        // Transparent, not nothing: clicks beside the picture are caught too.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (_picture is not null)
        {
            var rect = PictureRect();
            dc.DrawImage(_picture, rect);
            if (IsKeyboardFocused && TryFindResource("AccentFillColorDefaultBrush") is Brush accent)
                dc.DrawRectangle(null, new Pen(accent, 2), Rect.Inflate(rect, -1, -1));
            return;
        }
        var text = new FormattedText(_note, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI Variable Text, Segoe UI"), 14,
            TryFindResource("TextFillColorSecondaryBrush") as Brush ?? SystemColors.GrayTextBrush,
            VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {
            MaxTextWidth = Math.Max(1, ActualWidth - 32),
            TextAlignment = TextAlignment.Center,
        };
        dc.DrawText(text, new Point(16, Math.Max(0, (ActualHeight - text.Height) / 2)));
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        _control?.Release(); // a key held while the window loses the keyboard is never seen coming up
        InvalidateVisual();
    }

    private bool PointAt(MouseEventArgs e, bool evenOutside)
    {
        if (_control is null) return false;
        var rect = PictureRect();
        var at = e.GetPosition(this);
        if ((!evenOutside && !rect.Contains(at)) || rect.Width < 1 || rect.Height < 1) return false;
        _control.PointAt((at.X - rect.X) / rect.Width, (at.Y - rect.Y) / rect.Height);
        return true;
    }

    protected override void OnMouseMove(MouseEventArgs e) => PointAt(e, evenOutside: IsMouseCaptured);

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        Focus();
        if (!PointAt(e, evenOutside: IsMouseCaptured)) return;
        CaptureMouse(); // a swipe may leave the picture
        _control!.Button(Bit(e.ChangedButton), true);
        e.Handled = true;
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        _control?.Button(Bit(e.ChangedButton), false);
        if (e is { LeftButton: MouseButtonState.Released, RightButton: MouseButtonState.Released, MiddleButton: MouseButtonState.Released,
                XButton1: MouseButtonState.Released, XButton2: MouseButtonState.Released }) ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        // Taken away (Alt+Tab in the middle of a swipe): the buttons coming up will not be seen.
        if (e.LeftButton == MouseButtonState.Pressed || e.RightButton == MouseButtonState.Pressed) _control?.Release();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (!PointAt(e, evenOutside: false)) return;
        _control!.Wheel(e.Delta, horizontal: false);
        e.Handled = true;
    }

    private static int Bit(MouseButton button) => button switch
    {
        MouseButton.Left => 0b00001,
        MouseButton.Right => 0b00010,
        MouseButton.Middle => 0b00100,
        MouseButton.XButton1 => 0b01000,
        _ => 0b10000,
    };

    /// <summary>
    /// Keys are taken as Windows sends them, before WPF makes Tab, Enter or the arrows do something in this window:
    /// which physical key it was is what the phone's keyboard needs.
    /// </summary>
    private void OnMessage(ref MSG m, ref bool handled)
    {
        if (handled || m.message is not (WM_KEYDOWN or WM_KEYUP or WM_SYSKEYDOWN or WM_SYSKEYUP)) return;
        if (!IsKeyboardFocused || _control is null) return;
        var down = m.message is WM_KEYDOWN or WM_SYSKEYDOWN;
        if (m.message == WM_SYSKEYDOWN && (int)m.wParam == VK_F4) return; // Alt+F4 closes this window
        var bits = (long)m.lParam;
        if (down && (int)m.wParam == VK_CONTROL && IsHalfOfAltGr(m))
        {
            handled = true;
            return;
        }
        handled = _control.Key(new ScanCode((ushort)((bits >> 16) & 0xFF), (bits & (1 << 24)) != 0), down);
    }

    /// <summary>Windows puts a Ctrl nobody pressed before every AltGr; on the phone it would spoil the character.</summary>
    private static bool IsHalfOfAltGr(MSG ctrl) =>
        ((long)ctrl.lParam & (1 << 24)) == 0
        && PeekMessageW(out var next, ctrl.hwnd, WM_KEYDOWN, WM_SYSKEYUP, 0)
        && next.message is WM_KEYDOWN or WM_SYSKEYDOWN && (int)next.wParam == VK_MENU
        && ((long)next.lParam & (1 << 24)) != 0 && next.time == ctrl.time;

    private const int WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105;
    private const int VK_CONTROL = 0x11, VK_MENU = 0x12, VK_F4 = 0x73;

    [DllImport("user32.dll")]
    private static extern bool PeekMessageW(out MSG message, nint window, uint from, uint to, uint remove);
}
