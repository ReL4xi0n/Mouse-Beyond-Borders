using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Mbb.Tray;

/// <summary>
/// The app's window: which phone is connected, where it sits around the monitors, and the settings.
/// Closing it only hides it; the app keeps running in the notification area.
/// </summary>
public partial class MainWindow : Window
{
    private readonly App _app;
    private bool _refreshing;

    internal MainWindow(App app)
    {
        _app = app;
        InitializeComponent();
        foreach (var speed in TrayIcon.Speeds)
            SpeedBox.Items.Add(new ComboBoxItem { Content = TrayIcon.SpeedLabel(speed), Tag = speed });
        Layout.PlacementChosen += placement => _app.SetPlacement(placement);
        _app.StateChanged += Refresh;
        Refresh();
    }

    private void Refresh()
    {
        _refreshing = true;
        try
        {
            var phone = _app.Phone;
            PhoneName.Text = phone?.Name ?? "Telefon";
            PhoneDetails.Text = phone is null
                ? "Bağlanınca telefonun bilgileri burada görünür."
                : $"{phone.Manufacturer} {phone.Model} · Android {phone.Android}";
            PhoneAddress.Text = phone is null ? _app.Address : $"{phone.Serial} · {phone.Address}";
            PhoneAddress.Visibility = string.IsNullOrEmpty(PhoneAddress.Text) ? Visibility.Collapsed : Visibility.Visible;

            var (text, brushKey) = _app.Status switch
            {
                LinkStatus.Connected => ("Bağlı", "SystemFillColorSuccessBrush"),
                LinkStatus.Connecting => ("Bağlanıyor…", "SystemFillColorCautionBrush"),
                _ => ("Bağlantı yok", "SystemFillColorNeutralBrush"),
            };
            StatusText.Text = text;
            StatusDot.Fill = TryFindResource(brushKey) as Brush ?? SystemColors.GrayTextBrush;
            ReconnectButton.IsEnabled = _app.Status != LinkStatus.Connecting;
            var detail = _app.Status == LinkStatus.Disconnected ? _app.StatusDetail : null;
            StatusDetail.Text = detail ?? "";
            StatusDetail.Visibility = string.IsNullOrEmpty(detail) ? Visibility.Collapsed : Visibility.Visible;

            Layout.Show(_app.Monitors, _app.Placement, phone?.Name ?? "Telefon");

            SpeedBox.SelectedItem = SpeedBox.Items.Cast<ComboBoxItem>()
                .MinBy(i => Math.Abs((double)i.Tag - _app.CursorSpeed));
            ClipboardBox.IsChecked = _app.ClipboardSyncEnabled;
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void Reconnect_Click(object sender, RoutedEventArgs e) => _app.Reconnect();

    private void SpeedBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_refreshing && SpeedBox.SelectedItem is ComboBoxItem { Tag: double speed }) _app.SetPointerSpeed(speed);
    }

    private void ClipboardBox_Click(object sender, RoutedEventArgs e) =>
        _app.SetClipboardSync(ClipboardBox.IsChecked == true);

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_app.IsExiting) return;
        e.Cancel = true;
        Hide();
    }

    /// <summary>Brings the window to the front, restoring it if it was minimised.</summary>
    public void Present()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }
}
