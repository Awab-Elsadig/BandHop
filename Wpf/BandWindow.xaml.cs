using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace BandHop;

public partial class BandWindow : Window
{
    private readonly BandGuard guard = new();
    private readonly DispatcherTimer timer;
    private ScanResult scan;
    private bool busy, loadingPicker, closed;

    public BandWindow()
    {
        InitializeComponent();
        timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        timer.Tick += async (_, _) => await MonitorBand();
        refresh.Click += async (_, _) => await Refresh(true);
        networks.SelectionChanged += (_, _) => { if (!loadingPicker) { DrawBands(); ShowConnection(); } };
        keep.Checked += (_, _) => SetBandPreference();
        keep.Unchecked += (_, _) => SetBandPreference();
        Loaded += FirstScan;
        Closed += (_, _) => { closed = true; timer.Stop(); };
    }

    private async void FirstScan(object sender, RoutedEventArgs args)
    {
        Loaded -= FirstScan;
        await Refresh(true);
    }

    private void SetBandPreference()
    {
        if (keep.IsChecked == true && CurrentPoint() is AccessPoint point)
            guard.Arm(point);
        else
            guard.Clear(keep.IsChecked == true ? "Select a band to start background checks." : null);
        UpdateGuard();
    }

    private void SetBusy(bool value)
    {
        busy = value;
        refresh.IsEnabled = !value;
        networks.IsEnabled = !value;
        keep.IsEnabled = !value;
        refresh.Content = value ? "Working…" : "Refresh";
        foreach (var element in bands.Children) if (element is FrameworkElement row) row.IsEnabled = !value;
    }

    private AccessPoint CurrentPoint() => scan?.Points.FirstOrDefault(x =>
        scan.Connected != null && x.Ssid == scan.Connected.Ssid &&
        StringComparer.OrdinalIgnoreCase.Equals(x.Bssid, scan.Connected.Bssid));

    private void UpdateGuard()
    {
        if (closed) return;
        if ((keep.IsChecked == true) && guard.Active)
        {
            if (!timer.IsEnabled) timer.Start();
        }
        else timer.Stop();
        guardStatus.Text = keep.IsChecked == true ? guard.Status + "\nChecks once a minute. Windows logs this as location access." : guard.Status ?? "";
        guardStatus.Visibility = guardStatus.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private async Task Refresh(bool full)
    {
        if (busy || closed) return;
        SetBusy(true);
        try
        {
            // Show what Windows already knows right away, then update it after the scan.
            if (scan == null && full)
            {
                scan = await Task.Run(() => ReadAdapter(false));
                if (closed) return;
                Render(true);
                DrawBands();
            }
            var result = await Task.Run(() => ReadAdapter(full));
            if (closed) return;
            scan = result;
            if ((keep.IsChecked == true) && !guard.Active && CurrentPoint() is AccessPoint point) guard.Arm(point);
            Render(true);
        }
        catch (Exception error) { ShowError(error); }
        finally { if (!closed) { SetBusy(false); DrawBands(); } }
    }

    private static ScanResult ReadAdapter(bool full)
    {
        using var wlan = new WlanClient();
        var adapters = wlan.Interfaces();
        var adapter = adapters.FirstOrDefault(x => x.State == 1) ?? adapters.FirstOrDefault();
        if (adapter == null) throw new InvalidOperationException("No Wi-Fi adapter found.");
        return wlan.Read(adapter.Id, adapter.Name, full);
    }

    private void Render(bool refreshPicker)
    {
        if (refreshPicker)
        {
            var names = scan.Points.Select(p => p.Ssid).Distinct(StringComparer.Ordinal)
                .OrderBy(name => name != scan.Connected?.Ssid).ThenBy(name => name).ToList();
            var selection = networks.SelectedItem as string;
            loadingPicker = true;
            networks.ItemsSource = names;
            networks.SelectedItem = names.Contains(selection) ? selection : names.FirstOrDefault();
            loadingPicker = false;
        }
        ShowConnection();
        UpdateGuard();
    }

    private void Say(string message)
    {
        status.Text = message ?? "";
        status.Visibility = status.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    // The highlighted band already shows the connection, so only speak up when it cannot.
    private void ShowConnection()
    {
        if (scan == null) return;
        var connected = scan.Connected?.Ssid;
        Say(scan.Points.Count == 0 ? "No nearby networks found" :
            connected == null ? "Not connected to Wi-Fi" :
            connected == networks.SelectedItem as string ? null : "Connected to " + connected);
    }

    private Brush Colour(string key) => (Brush)FindResource(key);

    private StackPanel SignalBars(int signal, bool connected)
    {
        int lit = signal >= 75 ? 4 : signal >= 50 ? 3 : signal >= 25 ? 2 : 1;
        var bars = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        for (int i = 1; i <= 4; i++)
            bars.Children.Add(new Rectangle
            {
                Width = 4, Height = 2 + i * 5, RadiusX = 1.5, RadiusY = 1.5, Margin = new Thickness(0, 0, 3, 0),
                VerticalAlignment = VerticalAlignment.Bottom, Fill = Colour(i > lit ? "BarOff" : connected ? "Accent" : "BarOn")
            });
        return bars;
    }

    private void DrawBands()
    {
        bands.Children.Clear();
        if (scan == null || networks.SelectedItem is not string selected) return;
        foreach (string band in new[] { "2.4 GHz", "5 GHz", "6 GHz" })
        {
            var available = scan.Points.Where(p => p.Ssid == selected && p.Band == band).OrderByDescending(p => p.Signal).ToList();
            var best = available.FirstOrDefault();
            if (best == null)
            {
                if (band != "6 GHz")
                    bands.Children.Add(new TextBlock { Text = band + "  ·  Not in range", Foreground = Colour("MutedText"), Margin = new Thickness(15, 2, 0, 10) });
                continue;
            }
            var current = available.FirstOrDefault(p => StringComparer.OrdinalIgnoreCase.Equals(p.Bssid, scan.Connected?.Bssid));
            var shown = current ?? best;
            var row = new DockPanel();
            FrameworkElement action;
            if (current != null)
                action = new TextBlock { Text = "Connected", Foreground = Colour("Accent"), FontWeight = FontWeights.SemiBold };
            else if (!scan.Profiles.ContainsKey(selected))
                action = new TextBlock { Text = "Connect in Windows first", Foreground = Colour("MutedText") };
            else
            {
                bool switching = scan.Connected?.Ssid == selected;
                var button = new Button { Content = switching ? "Switch" : "Connect", MinWidth = 80, IsEnabled = !busy };
                AutomationProperties.SetName(button, (switching ? "Switch to " : "Connect on ") + band);
                button.Click += async (_, _) => await Switch(best);
                action = button;
            }
            action.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(action, Dock.Right);
            row.Children.Add(action);
            row.Children.Add(SignalBars(shown.Signal, current != null));
            var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            labels.Children.Add(new TextBlock { Text = band, FontSize = 16, FontWeight = FontWeights.SemiBold });
            labels.Children.Add(new TextBlock { Text = shown.Signal + "% signal", Foreground = Colour("MutedText") });
            row.Children.Add(labels);
            bands.Children.Add(new Border
            {
                Style = (Style)FindResource(current != null ? "ConnectedPanel" : "Panel"), Margin = new Thickness(0, 0, 0, 8), Child = row,
                ToolTip = $"Channel {shown.Channel}  ·  {shown.Rssi} dBm\nAccess point {shown.Bssid}"
            });
        }
    }

    private void ShowError(Exception error)
    {
        if (closed) return;
        if (error is UnauthorizedAccessException)
        {
            keep.IsChecked = false;
            guard.Clear("Windows blocked Wi-Fi details. Background checks are off.");
            UpdateGuard();
        }
        Say("Could not read Wi-Fi. " + error.Message);
    }

    private async Task MonitorBand()
    {
        if (closed || busy || !(keep.IsChecked == true) || !guard.Active || scan == null) return;
        SetBusy(true);
        try
        {
            var snapshot = scan;
            var now = await Task.Run(() =>
            {
                using var wlan = new WlanClient();
                return wlan.Current(snapshot.InterfaceId);
            });
            if (closed) return;
            if (guard.IsKept(snapshot, now))
            {
                // Usual case: nothing moved, so skip reading every nearby access point.
                scan.Connected = now;
                guard.Evaluate(scan, DateTime.UtcNow);
                Render(false);
                return;
            }
            scan = await Task.Run(() =>
            {
                using var wlan = new WlanClient();
                return wlan.Read(snapshot.InterfaceId, snapshot.InterfaceName, false);
            });
            if (closed) return;
            var target = guard.Evaluate(scan, DateTime.UtcNow);
            if (!guard.Active)
            {
                string reason = guard.Status;
                keep.IsChecked = false;
                guard.Clear(reason);
            }
            if (target != null)
            {
                var profile = scan.Profiles[target.Ssid];
                var adapterName = scan.InterfaceName;
                scan = await Task.Run(() =>
                {
                    using var wlan = new WlanClient();
                    var current = wlan.Current(target.InterfaceId);
                    if (current?.Ssid == target.Ssid)
                    {
                        wlan.Connect(target.InterfaceId, profile, target.Mac);
                        wlan.WaitForAccessPoint(target.InterfaceId, target.Bssid, 5000);
                    }
                    return wlan.Read(target.InterfaceId, adapterName, false);
                });
            }
            if (!closed) Render(false);
        }
        catch (Exception error) { ShowError(error); }
        finally { if (!closed) { SetBusy(false); DrawBands(); } }
    }

    private async Task Switch(AccessPoint target)
    {
        if (busy || closed || !scan.Profiles.TryGetValue(target.Ssid, out string profile)) return;
        if ((keep.IsChecked == true)) { guard.Arm(target); UpdateGuard(); }
        SetBusy(true);
        Say("Switching to " + target.Band + ". Wi-Fi may briefly disconnect.");
        try
        {
            var result = await Task.Run(() =>
            {
                using var wlan = new WlanClient();
                var current = wlan.Current(target.InterfaceId);
                if (StringComparer.OrdinalIgnoreCase.Equals(current?.Bssid, target.Bssid)) return "Already connected.";
                if (current != null) { wlan.Disconnect(target.InterfaceId); Thread.Sleep(350); }
                try { wlan.Connect(target.InterfaceId, profile, target.Mac); }
                catch { try { wlan.Connect(target.InterfaceId, profile, null); } catch { } throw; }
                if (wlan.WaitForAccessPoint(target.InterfaceId, target.Bssid, 12000)) return "Switched to " + target.Band + ".";
                if (wlan.Current(target.InterfaceId) != null) return "Windows selected another access point.";
                wlan.Connect(target.InterfaceId, profile, null);
                return "Requested a normal connection to the saved network.";
            });
            if (closed) return;
            SetBusy(false);
            await Refresh(false);
            if (!closed && scan?.Connected != null) Say(result);
        }
        catch (Exception error) { ShowError(error); }
        finally { if (!closed) { SetBusy(false); DrawBands(); } }
    }
}


