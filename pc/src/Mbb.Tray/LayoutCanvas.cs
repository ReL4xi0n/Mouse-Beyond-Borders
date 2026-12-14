using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using Mbb.Core.Input;
using Mbb.Core.Layout;
using Rect = System.Windows.Rect; // screen rectangles are written Mbb.Core.Layout.Rect

namespace Mbb.Tray;

/// <summary>
/// Draws the monitors as Windows arranges them and the phone on the edge it sits at, the way it lies on the desk
/// (its camera marks the top). Pressing anywhere shows where the phone would snap (the nearest free monitor side);
/// releasing puts it there, so a drag and a single click both work. Dropped close to the monitor the phone lies
/// along that side, pulled further out it stands across it. A click on the phone itself turns it upside down.
/// Arrow keys move it to that side of its monitor; R turns it a quarter.
/// </summary>
internal sealed class LayoutCanvas : FrameworkElement
{
    private const double Padding = 12;
    private const double ClickSlop = 4;     // a press that moves less than this is a click, not a drag

    private IReadOnlyList<MonitorInfo> _monitors = [];
    private PhonePlacement _placement = PhonePlacement.Default;
    private PhonePlacement? _preview;
    private Point _pressedAt;
    private bool _pressedOnPhone, _dragging;
    private string _phoneName = "Telefon";

    /// <summary>Raised when the user drops the phone on a free side.</summary>
    public event Action<PhonePlacement>? PlacementChosen;

    public LayoutCanvas()
    {
        Focusable = true;
        FocusVisualStyle = null; // drawn in OnRender, around the phone
        Cursor = Cursors.Hand;
        AutomationProperties.SetName(this, "Telefonun yeri");
        AutomationProperties.SetHelpText(this,
            "Ok tuşlarıyla telefonu monitörünün o kenarına taşıyın; imleç telefona o kenardan geçer. " +
            "R tuşu telefonu çeyrek tur döndürür.");
    }

    public void Show(IReadOnlyList<MonitorInfo> monitors, PhonePlacement placement, string phoneName)
    {
        _monitors = monitors;
        _placement = placement;
        _phoneName = phoneName;
        InvalidateVisual();
    }

    // --- geometry: screen pixels <-> this control ---

    private (double Scale, double OffsetX, double OffsetY) Transform()
    {
        if (_monitors.Count == 0 || ActualWidth <= 0 || ActualHeight <= 0) return (1, 0, 0);
        // Leave room around the monitors for the phone on any side, standing across it (its deepest shape).
        var margin = _monitors.Max(PhoneLayout.PhoneUnit) * (PhoneLayout.PhoneLong + PhoneLayout.PhoneGap);
        var (marginX, marginY) = (margin, margin);
        var left = _monitors.Min(m => m.Bounds.Left) - marginX;
        var top = _monitors.Min(m => m.Bounds.Top) - marginY;
        var width = _monitors.Max(m => m.Bounds.Right) + marginX - left;
        var height = _monitors.Max(m => m.Bounds.Bottom) + marginY - top;
        var scale = Math.Min((ActualWidth - 2 * Padding) / width, (ActualHeight - 2 * Padding) / height);
        // Centre the drawing.
        var offsetX = (ActualWidth - width * scale) / 2 - left * scale;
        var offsetY = (ActualHeight - height * scale) / 2 - top * scale;
        return (scale, offsetX, offsetY);
    }

    private Rect ToView(Mbb.Core.Layout.Rect r)
    {
        var (s, ox, oy) = Transform();
        return new Rect(r.Left * s + ox, r.Top * s + oy, r.Width * s, r.Height * s);
    }

    private Point ToScreen(Point p)
    {
        var (s, ox, oy) = Transform();
        return new Point((p.X - ox) / s, (p.Y - oy) / s);
    }

    /// <summary>The monitor whose side holds the zone (the zone may have fallen back to the primary).</summary>
    private MonitorInfo? MonitorOf(EdgeZone zone) => _monitors.FirstOrDefault(m => zone.Side switch
    {
        ScreenSide.Top => m.Bounds.Top == zone.Line && m.Bounds.Left <= zone.From && zone.To <= m.Bounds.Right,
        ScreenSide.Bottom => m.Bounds.Bottom == zone.Line && m.Bounds.Left <= zone.From && zone.To <= m.Bounds.Right,
        ScreenSide.Left => m.Bounds.Left == zone.Line && m.Bounds.Top <= zone.From && zone.To <= m.Bounds.Bottom,
        _ => m.Bounds.Right == zone.Line && m.Bounds.Top <= zone.From && zone.To <= m.Bounds.Bottom,
    });

    /// <summary>The phone in screen pixels, just outside the monitor and centred on the zone, lying as placed.</summary>
    private (Mbb.Core.Layout.Rect Phone, EdgeZone Zone)? PhoneRect(PhonePlacement placement)
    {
        if (_monitors.Count == 0) return null;
        var zone = PhoneLayout.Zone(_monitors, placement);
        var monitor = MonitorOf(zone);
        if (monitor is null) return null;
        var unit = PhoneLayout.PhoneUnit(monitor);
        var along = PhoneLayout.LiesAlong(zone.Side, placement.Turn);
        var span = (int)(unit * (along ? PhoneLayout.PhoneLong : PhoneLayout.PhoneShort));
        var depth = (int)(unit * (along ? PhoneLayout.PhoneShort : PhoneLayout.PhoneLong));
        var gap = (int)(unit * PhoneLayout.PhoneGap);
        var from = (zone.From + zone.To) / 2 - span / 2;
        var to = from + span;
        var r = zone.Side switch
        {
            ScreenSide.Top => new Mbb.Core.Layout.Rect(from, zone.Line - gap - depth, to, zone.Line - gap),
            ScreenSide.Bottom => new Mbb.Core.Layout.Rect(from, zone.Line + gap, to, zone.Line + gap + depth),
            ScreenSide.Left => new Mbb.Core.Layout.Rect(zone.Line - gap - depth, from, zone.Line - gap, to),
            _ => new Mbb.Core.Layout.Rect(zone.Line + gap, from, zone.Line + gap + depth, to),
        };
        return (r, zone);
    }

    // --- drawing ---

    private Brush Res(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;

    protected override void OnRender(DrawingContext dc)
    {
        // Hit-testing everywhere, so a press on empty space also places the phone.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (_monitors.Count == 0) return;

        var monitorFill = Res("CardBackgroundFillColorSecondaryBrush", SystemColors.ControlBrush);
        var stroke = new Pen(Res("ControlStrokeColorDefaultBrush", SystemColors.ControlDarkBrush), 1);
        var text = Res("TextFillColorPrimaryBrush", SystemColors.ControlTextBrush);
        var secondary = Res("TextFillColorSecondaryBrush", SystemColors.GrayTextBrush);
        var accent = Res("AccentFillColorDefaultBrush", SystemColors.HighlightBrush);
        var onAccent = Res("TextOnAccentFillColorPrimaryBrush", SystemColors.HighlightTextBrush);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        for (var i = 0; i < _monitors.Count; i++)
        {
            var m = _monitors[i];
            var r = ToView(m.Bounds);
            dc.DrawRoundedRectangle(monitorFill, stroke, r, 4, 4);
            var number = Text((i + 1).ToString(CultureInfo.InvariantCulture), Math.Clamp(r.Height / 4, 12, 28),
                FontWeights.SemiBold, text, dpi);
            var label = m.Primary ? Text("Ana ekran", 12, FontWeights.Normal, secondary, dpi) : null;
            var total = number.Height + (label?.Height ?? 0);
            dc.DrawText(number, new Point(r.X + (r.Width - number.Width) / 2, r.Y + (r.Height - total) / 2));
            if (label is not null && label.Width < r.Width - 8)
                dc.DrawText(label, new Point(r.X + (r.Width - label.Width) / 2, r.Y + (r.Height - total) / 2 + number.Height));
        }

        var shown = _preview ?? _placement;
        if (PhoneRect(shown) is not { } phone) return;
        var view = ToView(phone.Phone);
        // The stretch of the monitor edge the pointer crosses.
        var z = phone.Zone;
        var (s, ox, oy) = Transform();
        var edgePen = new Pen(accent, 3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (z.Side.IsHorizontal())
            dc.DrawLine(edgePen, new Point(z.From * s + ox, z.Line * s + oy), new Point(z.To * s + ox, z.Line * s + oy));
        else
            dc.DrawLine(edgePen, new Point(z.Line * s + ox, z.From * s + oy), new Point(z.Line * s + ox, z.To * s + oy));

        dc.PushOpacity(_preview is null ? 1 : 0.75);
        var thin = Math.Min(view.Width, view.Height);
        var radius = thin * 0.18;
        dc.DrawRoundedRectangle(accent, null, view, radius, radius);

        // The camera, at the phone's top: which way the top points is what turns the mouse on the phone.
        var inset = thin * 0.16;
        var camera = (shown.Turn & 3) switch
        {
            0 => new Point(view.X + view.Width / 2, view.Y + inset),
            1 => new Point(view.X + inset, view.Y + view.Height / 2),
            2 => new Point(view.X + view.Width / 2, view.Bottom - inset),
            _ => new Point(view.Right - inset, view.Y + view.Height / 2),
        };
        var dot = Math.Max(1.5, thin * 0.06);
        dc.DrawEllipse(onAccent, null, camera, dot, dot);

        // The name runs along the long side.
        var tall = view.Height > view.Width;
        var name = Text(_phoneName, 12, FontWeights.SemiBold, onAccent, dpi);
        name.MaxTextWidth = Math.Max(1, (tall ? view.Height : view.Width) - 2 * inset - 2 * dot - 8);
        name.MaxLineCount = 1;
        name.Trimming = TextTrimming.CharacterEllipsis;
        if (thin >= name.Height)
        {
            var mid = new Point(view.X + view.Width / 2, view.Y + view.Height / 2);
            if (tall) dc.PushTransform(new RotateTransform(-90, mid.X, mid.Y));
            dc.DrawText(name, new Point(mid.X - name.Width / 2, mid.Y - name.Height / 2));
            if (tall) dc.Pop();
        }
        dc.Pop();

        // A focus ring only when the keyboard brought focus here, as Windows does.
        if (IsKeyboardFocused && InputManager.Current.MostRecentInputDevice is KeyboardDevice)
        {
            var focus = view;
            focus.Inflate(3, 3);
            dc.DrawRoundedRectangle(null, new Pen(text, 2), focus, radius + 3, radius + 3);
        }
    }

    private FormattedText Text(string s, double size, FontWeight weight, Brush brush, double dpi) =>
        new(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, weight, FontStretches.Normal),
            size, brush, dpi);

    // --- input ---

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        CaptureMouse();
        var p = e.GetPosition(this);
        _pressedAt = p;
        // On the phone a press may be a click that turns it; anywhere else it already shows where it would go.
        _pressedOnPhone = PhoneRect(_placement) is { } phone && ToView(phone.Phone).Contains(p);
        _dragging = !_pressedOnPhone;
        if (_dragging) UpdatePreview(p);
        Cursor = Cursors.SizeAll;
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!IsMouseCaptured) return;
        var p = e.GetPosition(this);
        if (!_dragging && (p - _pressedAt).Length >= ClickSlop) _dragging = true;
        if (_dragging) UpdatePreview(p);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!IsMouseCaptured) return;
        var dragged = _dragging;
        var shape = (_preview ?? _placement).Turn;
        ReleaseMouseCapture(); // OnLostMouseCapture clears the preview
        if (!dragged)
            Choose(_placement with { Turn = (_placement.Turn + 2) & 3 }); // a click on the phone: upside down
        else if (Snap(e.GetPosition(this), shape) is { } chosen)
            Choose(chosen);
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        _preview = null;
        _dragging = false;
        Cursor = Cursors.Hand;
        InvalidateVisual();
    }

    /// <summary>Where a drop at p puts the phone, starting from the shape it has now (see PhoneLayout.Snap).</summary>
    private PhonePlacement? Snap(Point p, int turn)
    {
        if (_monitors.Count == 0) return null;
        var screen = ToScreen(p);
        return PhoneLayout.Snap(_monitors, screen.X, screen.Y, turn);
    }

    private void UpdatePreview(Point p)
    {
        // From the previewed shape, so the band between "along" and "across" keeps what is on screen.
        _preview = Snap(p, (_preview ?? _placement).Turn); // null: no free side, nothing previewed
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.R && _monitors.Count > 0)
        {
            e.Handled = true;
            Choose(_placement with { Turn = (_placement.Turn + 1) & 3 });
            return;
        }
        ScreenSide? side = e.Key switch
        {
            Key.Left => ScreenSide.Left,
            Key.Right => ScreenSide.Right,
            Key.Up => ScreenSide.Top,
            Key.Down => ScreenSide.Bottom,
            _ => null,
        };
        if (side is null || _monitors.Count == 0) return;
        e.Handled = true;
        var monitor = MonitorOf(PhoneLayout.Zone(_monitors, _placement)) ?? PhoneLayout.Primary(_monitors);
        var wanted = new PhonePlacement(monitor.Device, side.Value, 0.5, _placement.Turn);
        if (PhoneLayout.Zone(_monitors, wanted) is var zone && zone.Side == side && MonitorOf(zone) == monitor)
            Choose(wanted);
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();

    private void Choose(PhonePlacement placement)
    {
        _placement = placement;
        InvalidateVisual();
        PlacementChosen?.Invoke(placement);
    }
}
