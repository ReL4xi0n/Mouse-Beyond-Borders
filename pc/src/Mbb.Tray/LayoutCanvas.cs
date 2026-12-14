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
/// Draws the monitors as Windows arranges them and the phone on the edge it sits at. Pressing anywhere shows where
/// the phone would snap (the nearest free monitor side); releasing puts it there, so a drag and a single click both
/// work. Arrow keys move it to that side of its monitor.
/// </summary>
internal sealed class LayoutCanvas : FrameworkElement
{
    private const double Padding = 12;
    private const double PhoneDepth = 0.25; // of the monitor's size across the side
    private const double PhoneGap = 0.03;   // between the monitor and the phone, of the same size

    private IReadOnlyList<MonitorInfo> _monitors = [];
    private PhonePlacement _placement = PhonePlacement.Default;
    private PhonePlacement? _preview;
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
            "Ok tuşlarıyla telefonu monitörünün o kenarına taşıyın; imleç telefona o kenardan geçer.");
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
        // Leave room around the monitors for the phone on any side: on the left and right it is as deep as a
        // quarter of a monitor's width, above and below a quarter of its height.
        var marginX = _monitors.Max(m => m.Bounds.Width) * (PhoneDepth + PhoneGap);
        var marginY = _monitors.Max(m => m.Bounds.Height) * (PhoneDepth + PhoneGap);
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

    /// <summary>The phone in screen pixels: its facing side spans the zone, just outside the monitor.</summary>
    private (Mbb.Core.Layout.Rect Phone, EdgeZone Zone)? PhoneRect(PhonePlacement placement)
    {
        if (_monitors.Count == 0) return null;
        var zone = PhoneLayout.Zone(_monitors, placement);
        var monitor = MonitorOf(zone);
        if (monitor is null) return null;
        var across = zone.Side.IsHorizontal() ? monitor.Bounds.Height : monitor.Bounds.Width;
        var depth = (int)(across * PhoneDepth);
        var gap = (int)(across * PhoneGap);
        var r = zone.Side switch
        {
            ScreenSide.Top => new Mbb.Core.Layout.Rect(zone.From, zone.Line - gap - depth, zone.To, zone.Line - gap),
            ScreenSide.Bottom => new Mbb.Core.Layout.Rect(zone.From, zone.Line + gap, zone.To, zone.Line + gap + depth),
            ScreenSide.Left => new Mbb.Core.Layout.Rect(zone.Line - gap - depth, zone.From, zone.Line - gap, zone.To),
            _ => new Mbb.Core.Layout.Rect(zone.Line + gap, zone.From, zone.Line + gap + depth, zone.To),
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
        var radius = Math.Min(view.Width, view.Height) * 0.18;
        dc.DrawRoundedRectangle(accent, null, view, radius, radius);
        var name = Text(_phoneName, 12, FontWeights.SemiBold, onAccent, dpi);
        name.MaxTextWidth = Math.Max(1, view.Width - 8);
        name.MaxLineCount = 1;
        name.Trimming = TextTrimming.CharacterEllipsis;
        if (view.Height >= name.Height)
            dc.DrawText(name, new Point(view.X + Math.Max(4, (view.Width - name.Width) / 2), view.Y + (view.Height - name.Height) / 2));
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
        UpdatePreview(e.GetPosition(this));
        Cursor = Cursors.SizeAll;
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (IsMouseCaptured) UpdatePreview(e.GetPosition(this));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!IsMouseCaptured) return;
        ReleaseMouseCapture(); // OnLostMouseCapture clears the preview
        var chosen = Snap(e.GetPosition(this));
        if (chosen is not null) Choose(chosen);
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        _preview = null;
        Cursor = Cursors.Hand;
        InvalidateVisual();
    }

    private PhonePlacement? Snap(Point p)
    {
        if (_monitors.Count == 0) return null;
        var screen = ToScreen(p);
        return PhoneLayout.Snap(_monitors, screen.X, screen.Y);
    }

    private void UpdatePreview(Point p)
    {
        _preview = Snap(p); // null: no free side, nothing previewed
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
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
        var wanted = new PhonePlacement(monitor.Device, side.Value, 0.5);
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
