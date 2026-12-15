using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Mbb.Core.Input;
using Mbb.Core.Layout;
using Mbb.Tray.Hooks;
using PxRect = Mbb.Core.Layout.Rect;
using Rect = System.Windows.Rect;

namespace Mbb.Tray;

/// <summary>
/// The monitor's ruler: a centimetre scale along the side the phone is at, a plate where the pointer crosses, and a
/// line through the plate's middle across the whole monitor. The phone shows a ruler of its own with a plate of its
/// own, set on the phone (<see cref="PhoneGate"/>). The pointer goes from the one plate to the other: green end to
/// green end, pink end to pink end. Only the plate takes clicks.
/// </summary>
internal sealed class EdgeRuler : IDisposable
{
    private const double ScaleDepth = 30, PlateDepth = 88, LineWidth = 3; // WPF units

    private readonly App _app;
    private readonly ScaleView _scaleView = new();
    private readonly PlateView _plateView;
    private readonly OverlayWindow _scale, _line, _plate;
    private readonly DispatcherTimer _raise = new() { Interval = TimeSpan.FromSeconds(1) };

    public EdgeRuler(App app)
    {
        _app = app;
        _plateView = new PlateView(app);
        _scale = new OverlayWindow(_scaleView, clickThrough: true);
        _line = new OverlayWindow(new LineView(), clickThrough: true);
        _plate = new OverlayWindow(_plateView, clickThrough: false);
        Update();
        foreach (var window in Windows) window.Show();
        Update(); // now each window knows its monitor's scale
        _app.StateChanged += Update;
        _raise.Tick += (_, _) => { foreach (var window in Windows) window.Raise(); };
        _raise.Start();
    }

    private OverlayWindow[] Windows => [_scale, _line, _plate]; // bottom to top

    private void Update()
    {
        if (_app.Monitors.Count == 0) return;
        var zone = PhoneLayout.Zone(_app.Monitors, _app.Placement);
        if (PhoneLayout.MonitorOf(_app.Monitors, zone) is not { } monitor) return;
        var b = monitor.Bounds;
        var (start, end) = zone.Side.IsHorizontal() ? (b.Left, b.Right) : (b.Top, b.Bottom);

        Strip(_scale, start, end, 0, ScaleDepth);
        Strip(_plate, zone.From, zone.To, 0, PlateDepth);
        var middle = (zone.From + zone.To) / 2;
        var half = Math.Max(1, (int)Math.Round(LineWidth * _line.Scale / 2));
        Strip(_line, middle - half, middle + half, 0, double.PositiveInfinity);

        var lengthMm = (end - start) / monitor.PxPerMm(zone.Side);
        _scaleView.Show(zone.Side, lengthMm);
        _plateView.Show(zone);

        // A strip along the side, from `near` to `far` units into the monitor.
        void Strip(OverlayWindow window, int from, int to, double near, double far)
        {
            PxRect Bounds()
            {
                var across = zone.Side.IsHorizontal() ? b.Height : b.Width;
                var (n, f) = ((int)(near * window.Scale), (int)Math.Min(across, far * window.Scale));
                return zone.Side switch
                {
                    ScreenSide.Top => new PxRect(from, b.Top + n, to, b.Top + f),
                    ScreenSide.Bottom => new PxRect(from, b.Bottom - f, to, b.Bottom - n),
                    ScreenSide.Left => new PxRect(b.Left + n, from, b.Left + f, to),
                    _ => new PxRect(b.Right - f, from, b.Right - n, to),
                };
            }
            var before = window.Scale;
            window.Place(Bounds());
            if (window.Scale != before) window.Place(Bounds()); // it crossed to a monitor with another scale
        }
    }

    public void Dispose()
    {
        _raise.Stop();
        _app.StateChanged -= Update;
        _app.PauseCrossing(false);
        foreach (var window in Windows) window.Close();
    }

    /// <summary>
    /// Draws in one frame for all four sides: u runs along the side (left to right, or bottom to top), d into
    /// the strip's depth, with the monitor's edge at <see cref="EdgeAt"/>.
    /// </summary>
    private abstract class SideView : FrameworkElement
    {
        protected static readonly Brush Sky = Frozen(0xFF, 0x4C, 0xC2, 0xFF), Navy = Frozen(0xFF, 0x10, 0x1A, 0x33),
            Shade = Frozen(0xD8, 0x18, 0x1C, 0x26), Orange = Frozen(0xFF, 0xFF, 0x7A, 0x00),
            Green = Frozen(0xFF, 0x1F, 0xD6, 0x8A), Pink = Frozen(0xFF, 0xFF, 0x4F, 0xA0), Light = Frozen(0xFF, 0xF4, 0xF7, 0xFB);

        protected ScreenSide Side { get; set; } = ScreenSide.Bottom;
        protected double Along => Side.IsHorizontal() ? ActualWidth : ActualHeight;
        protected double Depth => Side.IsHorizontal() ? ActualHeight : ActualWidth;
        protected bool EdgeIsFar => Side is ScreenSide.Bottom or ScreenSide.Right;
        protected double EdgeAt => EdgeIsFar ? Depth : 0;

        /// <summary>The depth that lies `distance` from the monitor's edge.</summary>
        protected double FromEdge(double distance) => EdgeIsFar ? Depth - distance : distance;

        protected sealed override void OnRender(DrawingContext dc)
        {
            if (!Side.IsHorizontal()) dc.PushTransform(new MatrixTransform(0, -1, 1, 0, 0, ActualHeight));
            Draw(dc);
            if (!Side.IsHorizontal()) dc.Pop();
        }

        protected abstract void Draw(DrawingContext dc);

        /// <summary>A number around (u, d), upright on every side.</summary>
        protected void Number(DrawingContext dc, int n, double u, double d, double size, Brush brush, bool bold = false)
        {
            var text = Text(n.ToString(CultureInfo.CurrentCulture), size, brush, bold);
            if (!Side.IsHorizontal()) dc.PushTransform(new RotateTransform(90, u, d));
            dc.DrawText(text, new Point(u - text.Width / 2, d - text.Height / 2));
            if (!Side.IsHorizontal()) dc.Pop();
        }

        protected FormattedText Text(string s, double size, Brush brush, bool bold = false) =>
            new(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal,
                    bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal),
                size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

        private static SolidColorBrush Frozen(byte a, byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            brush.Freeze();
            return brush;
        }
    }

    /// <summary>Centimetres along the whole side, counted from the monitor's middle.</summary>
    private sealed class ScaleView : SideView
    {
        private double _lengthMm = 1;

        public void Show(ScreenSide side, double lengthMm)
        {
            if (side == Side && lengthMm == _lengthMm) return;
            (Side, _lengthMm) = (side, lengthMm);
            InvalidateVisual();
        }

        protected override void Draw(DrawingContext dc)
        {
            dc.DrawRectangle(Shade, null, new Rect(0, 0, Along, Depth));
            var pen = new Pen(Light, 1);
            var perMm = Along / _lengthMm;
            for (var half = 0; half * 5 <= _lengthMm / 2; half++) // every 5 mm
            {
                var cm = half / 2;
                var whole = half % 2 == 0;
                var length = half == 0 ? Depth : !whole ? 4 : cm % 5 == 0 ? 11 : 7;
                foreach (var sign in half == 0 ? [1] : new[] { -1, 1 })
                {
                    var u = Along / 2 + sign * half * 5 * perMm;
                    dc.DrawLine(half == 0 ? new Pen(Orange, 3) : pen, new Point(u, EdgeAt), new Point(u, FromEdge(length)));
                    if (!whole || cm % 5 != 0 || cm == 0) continue;
                    if (u > 8 && u < Along - 8) Number(dc, cm, u, FromEdge(19), 11, Light);
                }
            }
        }
    }

    /// <summary>The plate's middle: light blue between dark borders, so it shows on any background.</summary>
    private sealed class LineView : FrameworkElement
    {
        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(Brushes.Black, null, new Rect(RenderSize));
            var core = ActualWidth < ActualHeight
                ? new Rect(ActualWidth / 3, 0, ActualWidth / 3, ActualHeight)
                : new Rect(0, ActualHeight / 3, ActualWidth, ActualHeight / 3);
            dc.DrawRectangle(Brushes.DeepSkyBlue, null, core);
        }
    }

    /// <summary>The stretch the pointer crosses: dragged to move it, by an end to resize it.</summary>
    private sealed class PlateView : SideView
    {
        private const double CloseSize = 26;

        private double Grip => Math.Min(14, Along / 3); // leaves a middle to hold on the shortest plate

        private enum Part { Body, Start, End, Close }

        private readonly App _app;
        private EdgeZone _zone;
        private Part? _held;
        private double _grab; // from the held point (middle or end) to the pointer, in pixels along the side

        public PlateView(App app) => _app = app;

        public void Show(EdgeZone zone)
        {
            _zone = zone;
            Side = zone.Side;
            InvalidateVisual();
        }

        private bool HasClose => Along >= 120; // a short plate is closed in the window, or with Esc there

        private Rect CloseBox => new(Along - Grip - 4 - CloseSize, FromEdge(Depth - 5) - (EdgeIsFar ? 0 : CloseSize), CloseSize, CloseSize);

        protected override void Draw(DrawingContext dc)
        {
            dc.DrawRectangle(Sky, null, new Rect(0, 0, Along, Depth));
            // The grips, in the colours of the phone's plate: the start is the left or upper end.
            foreach (var u in new[] { 0, Along - Grip })
            {
                dc.DrawRectangle((u == 0) == Side.IsHorizontal() ? Green : Pink, null, new Rect(u, 0, Grip, Depth));
                foreach (var du in new[] { -2.0, 2.0 })
                    dc.DrawLine(new Pen(Navy, 1.5), new Point(u + Grip / 2 + du, Depth / 2 - 8), new Point(u + Grip / 2 + du, Depth / 2 + 8));
            }
            Scale(dc);
            // The middle, with an arrow onto the phone.
            var mid = Along / 2;
            dc.DrawLine(new Pen(Navy, 2), new Point(mid, FromEdge(ScaleDepth + 4)), new Point(mid, FromEdge(Depth)));
            var arrow = new StreamGeometry();
            using (var g = arrow.Open())
            {
                g.BeginFigure(new Point(mid, EdgeAt), isFilled: true, isClosed: true);
                g.LineTo(new Point(mid - 9, FromEdge(13)), true, false);
                g.LineTo(new Point(mid + 9, FromEdge(13)), true, false);
            }
            dc.DrawGeometry(Navy, null, arrow);

            var monitor = PhoneLayout.MonitorOf(_app.Monitors, _zone);
            var cm = monitor is null ? 0 : (_zone.To - _zone.From) / monitor.PxPerMm(_zone.Side) / 10;
            var width = mid - Grip - 24;
            TwoLines(Grip + 10, width, "Telefona geçiş", $"{cm:0.0} cm");
            TwoLines(mid + 14, width, "Orta", OffsetText());
            if (!HasClose) return;

            var x = CloseBox;
            x.Inflate(-8, -8);
            var cross = new Pen(Navy, 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            dc.DrawLine(cross, x.TopLeft, x.BottomRight);
            dc.DrawLine(cross, x.TopRight, x.BottomLeft);

            void TwoLines(double u, double max, string first, string second)
            {
                if (max < 20) return;
                var (a, b) = (Text(first, 13, Navy, bold: true), Text(second, 13, Navy));
                foreach (var t in new[] { a, b })
                {
                    t.MaxLineCount = 1;
                    t.Trimming = TextTrimming.CharacterEllipsis;
                }
                (a.MaxTextWidth, b.MaxTextWidth) = (u > mid ? Math.Max(20, max - CloseSize) : max, max);
                var top = FromEdge((Depth + ScaleDepth) / 2) - (a.Height + b.Height) / 2;
                dc.DrawText(a, new Point(u, top));
                dc.DrawText(b, new Point(u, top + a.Height));
            }
        }

        /// <summary>The monitor's scale again, which the plate covers: every 5 mm, each centimetre numbered.</summary>
        private void Scale(DrawingContext dc)
        {
            if (Ruler.StretchMm(_app.Monitors, _app.Placement) is not var (start, end) || end <= start) return;
            for (var half = (int)Math.Ceiling(start / 5); half * 5 <= end; half++)
            {
                var part = (half * 5 - start) / (end - start);
                var u = (Side.IsHorizontal() ? part : 1 - part) * Along; // u runs upwards on the left and right sides
                var whole = half % 2 == 0;
                if (half == 0) dc.DrawLine(new Pen(Orange, 3), new Point(u, EdgeAt), new Point(u, FromEdge(ScaleDepth)));
                if (half == 0 || u < Grip || u > Along - Grip) continue;
                dc.DrawLine(new Pen(Navy, 1.5), new Point(u, EdgeAt), new Point(u, FromEdge(whole ? 12 : 6)));
                if (whole && u > Grip + 6 && u < Along - Grip - 6)
                    Number(dc, Math.Abs(half / 2), u, FromEdge(22), 13, Navy, bold: true);
            }
        }

        private string OffsetText()
        {
            var cm = Math.Round(Ruler.OffsetMm(_app.Monitors, _app.Placement) / 10, 1);
            if (cm == 0) return "tam ortada";
            var where = Side.IsHorizontal() ? cm < 0 ? "solda" : "sağda" : cm < 0 ? "yukarıda" : "aşağıda";
            return $"{Math.Abs(cm):0.0} cm {where}";
        }

        private Part PartAt(Point p)
        {
            var q = Side.IsHorizontal() ? p : new Point(ActualHeight - p.Y, p.X);
            if (HasClose && CloseBox.Contains(q)) return Part.Close;
            var low = q.X < Grip;
            if (!low && q.X <= Along - Grip) return Part.Body;
            return low == Side.IsHorizontal() ? Part.Start : Part.End; // u runs upwards on the left and right sides
        }

        private double PointerAlong(out Native.POINT at)
        {
            Native.GetCursorPos(out at);
            return Side.IsHorizontal() ? at.X : at.Y;
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            e.Handled = true;
            var part = PartAt(e.GetPosition(this));
            if (part == Part.Close)
            {
                Dispatcher.BeginInvoke(_app.CloseRuler); // not from inside this window's own click
                return;
            }
            if (e.ClickCount == 2)
            {
                _app.SetPlacement(_app.Placement with { Size = _app.KnownPhoneSize });
                return;
            }
            _held = part;
            _grab = PointerAlong(out _) - part switch
            {
                Part.Start => _zone.From,
                Part.End => _zone.To,
                _ => (_zone.From + _zone.To) / 2.0,
            };
            _app.PauseCrossing(true); // the drag runs right along the edge that leads to the phone
            CaptureMouse();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_held is not { } held)
            {
                Cursor = PartAt(e.GetPosition(this)) switch
                {
                    Part.Close => Cursors.Hand,
                    Part.Body => Cursors.SizeAll,
                    _ => Side.IsHorizontal() ? Cursors.SizeWE : Cursors.SizeNS,
                };
                return;
            }
            var along = PointerAlong(out var at) - _grab;
            var side = Side;
            var next = held switch
            {
                Part.Body when side.IsHorizontal() => Ruler.Move(_app.Monitors, _app.Placement, along, at.Y),
                Part.Body => Ruler.Move(_app.Monitors, _app.Placement, at.X, along),
                _ => Ruler.Resize(_app.Monitors, _app.Placement, held == Part.Start, along),
            };
            if (next == _app.Placement) return;
            if (next.Side != side) _grab = 0; // on another side the plate hangs by its middle
            _app.PreviewPlacement(next);
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            if (_held is null) return;
            _held = null;
            _app.SetPlacement(_app.Placement);
            _app.PauseCrossing(false);
        }
    }
}
