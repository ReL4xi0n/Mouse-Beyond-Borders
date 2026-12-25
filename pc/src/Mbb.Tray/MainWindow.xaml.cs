using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Mbb.Core.Adb;

namespace Mbb.Tray;

/// <summary>
/// The app's window: which phone is connected, where it sits around the monitors, and the settings.
/// Closing it only hides it; the app keeps running in the notification area.
/// </summary>
public partial class MainWindow : Window
{
    private readonly App _app;
    private bool _refreshing;
    /// <summary>Why the last attempt failed; null once connected (or before anything failed).</summary>
    private string? _lastFailure;

    internal MainWindow(App app)
    {
        _app = app;
        InitializeComponent();
        foreach (var speed in TrayIcon.Speeds)
            SpeedBox.Items.Add(new ComboBoxItem { Content = TrayIcon.SpeedLabel(speed), Tag = speed });
        Layout.PlacementChosen += placement => _app.SetPlacement(placement);
        _app.StateChanged += Refresh;
        IsVisibleChanged += (_, _) => ShowScreen();
        Activated += (_, _) => _app.LookSooner();
        StateChanged += (_, _) => ShowScreen();
        Loaded += (_, _) =>
        {
            // On a small monitor the settings scroll instead of running off it.
            if (ActualHeight <= SystemParameters.WorkArea.Height) return;
            SizeToContent = SizeToContent.Manual;
            (Top, Height) = (SystemParameters.WorkArea.Top, SystemParameters.WorkArea.Height);
        };
        Width = SettingsWidth + (_app.ShowScreen ? ScreenWidth : 0);
        Refresh();
    }

    private const double SettingsWidth = 600, ScreenWidth = 720;
    private bool? _screenShown;

    /// <summary>The phone records its screen only while it can be seen here.</summary>
    private void ShowScreen()
    {
        var on = _app.ShowScreen;
        if (_screenShown is { } was && was != on && WindowState == WindowState.Normal)
            Width = Math.Max(MinWidth, ActualWidth + (on ? ScreenWidth : -ScreenColumn.ActualWidth));
        _screenShown = on;
        ScreenPanel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        SettingsColumn.Width = on ? new GridLength(SettingsWidth - 16) : new GridLength(1, GridUnitType.Star);
        ScreenColumn.Width = on ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        var seen = on && IsVisible && WindowState != WindowState.Minimized;
        Screen.Show(seen ? _app.Link : null, "Telefon bağlanınca ekranı burada görünür.");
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
            // Background retries flip the status to Connecting for a moment every few seconds. Once an attempt
            // has failed, keep the reason and the manual panel in place until a connect succeeds, so the
            // window does not jump and the boxes being typed into do not vanish under the cursor.
            if (_app.Status == LinkStatus.Disconnected) _lastFailure = _app.StatusDetail ?? "";
            else if (_app.Status == LinkStatus.Connected) _lastFailure = null;
            StatusDetail.Text = _lastFailure ?? "";
            StatusDetail.Visibility = string.IsNullOrEmpty(_lastFailure) ? Visibility.Collapsed : Visibility.Visible;
            ManualPanel.Visibility = _lastFailure is null ? Visibility.Collapsed : Visibility.Visible;
            UsbPanel.Visibility = _app.DropsWithUsb ? Visibility.Visible : Visibility.Collapsed;

            Layout.Show(_app.Monitors, _app.Placement, phone?.Name ?? "Telefon");

            SpeedBox.SelectedItem = SpeedBox.Items.Cast<ComboBoxItem>()
                .MinBy(i => Math.Abs((double)i.Tag - _app.CursorSpeed));
            ClipboardBox.IsChecked = _app.ClipboardSyncEnabled;
            RulerButton.IsChecked = _app.RulerOpen;
            InstallBox.IsChecked = _app.InstallPhoneApp;
            ScreenBox.IsChecked = _app.ShowScreen;
            ShowScreen();
            InstallBox.IsEnabled = _app.Status != LinkStatus.Connecting; // a change connects again
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void Reconnect_Click(object sender, RoutedEventArgs e) => _app.Reconnect();

    private async void UsbButton_Click(object sender, RoutedEventArgs e)
    {
        UsbButton.IsEnabled = false;
        try
        {
            var error = await _app.TurnOnUsbDebuggingAsync();
            UsbError.Text = error ?? "";
            UsbError.Visibility = error is null ? Visibility.Collapsed : Visibility.Visible;
        }
        finally
        {
            UsbButton.IsEnabled = true;
        }
    }

    private void Connect_Click(object sender, RoutedEventArgs e)
    {
        if (AddressInput.Address(AddressBox.Text) is not { } address)
        {
            ShowManualError("Adres anlaşılamadı. Örnek: 10.5.201.186:37573");
            return;
        }
        ShowManualError(null);
        _app.ConnectTo(address);
    }

    private async void Pair_Click(object sender, RoutedEventArgs e)
    {
        var pairing = AddressInput.Pairing(PairAddressBox.Text, PairCodeBox.Text);
        if (pairing is null)
        {
            ShowManualError("Eşleştirme ekranındaki adresi ve 6 haneli kodu yazın. Örnek: 10.5.201.186:35777 ve 318798");
            return;
        }
        var (address, code) = pairing.Value;
        ShowManualError(null);
        PairButton.IsEnabled = false;
        PairButton.Content = "Eşleştiriliyor…";
        try
        {
            var error = await _app.PairAsync(address, code);
            ShowManualError(error);
            if (error is null) PairCodeBox.Clear(); // a code works only once
        }
        finally
        {
            PairButton.IsEnabled = true;
            PairButton.Content = "Eşleştir";
        }
    }

    private void AddressBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Connect_Click(sender, e);
    }

    private void PairBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && PairButton.IsEnabled) Pair_Click(sender, e);
    }

    private void ShowManualError(string? message)
    {
        ManualError.Text = message ?? "";
        ManualError.Visibility = message is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void SpeedBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_refreshing && SpeedBox.SelectedItem is ComboBoxItem { Tag: double speed }) _app.SetPointerSpeed(speed);
    }

    // Checked/Unchecked rather than Click: a screen reader switches these without clicking.
    private void ClipboardBox_Changed(object sender, RoutedEventArgs e)
    {
        if (!_refreshing) _app.SetClipboardSync(ClipboardBox.IsChecked == true);
    }

    private void ScreenBox_Changed(object sender, RoutedEventArgs e)
    {
        if (!_refreshing) _app.SetShowScreen(ScreenBox.IsChecked == true);
    }

    private void RulerButton_Changed(object sender, RoutedEventArgs e)
    {
        if (_refreshing) return;
        if (RulerButton.IsChecked == true) _app.OpenRuler();
        else _app.CloseRuler();
    }

    /// <summary>A click beside the phone's screen gives the keyboard back, also where nothing takes it.</summary>
    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        if (Screen.IsKeyboardFocused && !Screen.IsMouseOver) Keyboard.ClearFocus();
        base.OnPreviewMouseDown(e);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _app.RulerOpen)
        {
            _app.CloseRuler();
            e.Handled = true;
        }
        base.OnPreviewKeyDown(e);
    }

    private void InstallBox_Changed(object sender, RoutedEventArgs e)
    {
        if (!_refreshing) _app.SetInstallPhoneApp(InstallBox.IsChecked == true);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_app.IsExiting) return;
        e.Cancel = true;
        _app.CloseRuler();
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
