using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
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
        networks.SelectionChanged += (_, _) => { if (!loadingPicker) DrawBands(); };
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
        guardStatus.Text = guard.Status ?? "Background checks are off. Windows logs Wi-Fi reads as location access.";
    }

    private async Task Refresh(bool full)
    {
        if (busy || closed) return;
        SetBusy(true);
        status.Text = "Scanning nearby networks";
        detail.Text = "";
        try
        {
            var result = await Task.Run(() =>
            {
                using var wlan = new WlanClient();
                var adapters = wlan.Interfaces();
                var adapter = adapters.FirstOrDefault(x => x.State == 1) ?? adapters.FirstOrDefault();
                if (adapter == null) throw new InvalidOperationException("No Wi-Fi adapter found.");
                return wlan.Read(adapter.Id, adapter.Name, full);
            });
            if (closed) return;
            scan = result;
            if ((keep.IsChecked == true) && !guard.Active && CurrentPoint() is AccessPoint point) guard.Arm(point);
            Render(true);
        }
        catch (Exception error) { ShowError(error); }
        finally { if (!closed) { SetBusy(false); DrawBands(); } }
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
        var current = CurrentPoint();
        status.Text = scan.Connected == null ? "Not connected" : scan.Connected.Ssid + (current == null ? "" : "  ·  " + current.Band);
        detail.Text = scan.Connected == null ? (scan.Points.Count == 0 ? "No nearby networks found" : scan.InterfaceName) :
            scan.Connected.Quality + "% signal" + (current == null ? "" : "  ·  Channel " + current.Channel) + "  ·  " + scan.Connected.Bssid;
        UpdateGuard();
    }

    private void DrawBands()
    {
        bands.Children.Clear();
        if (scan == null || networks.SelectedItem is not string selected) return;
        foreach (string band in new[] { "2.4 GHz", "5 GHz", "6 GHz" })
        {
            var available = scan.Points.Where(p => p.Ssid == selected && p.Band == band).OrderByDescending(p => p.Signal).ToList();
            var best = available.FirstOrDefault();
            if (best == null && band == "6 GHz") continue;
            var current = available.FirstOrDefault(p => StringComparer.OrdinalIgnoreCase.Equals(p.Bssid, scan.Connected?.Bssid));
            var shown = current ?? best;
            var row = new Grid();
            row.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            var labels = new StackPanel { Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            labels.Children.Add(new TextBlock { Text = band, FontSize = 16 });
            labels.Children.Add(new TextBlock { Text = shown == null ? "No access points nearby" :
                $"{shown.Signal}% signal  ·  Channel {shown.Channel}  ·  {shown.Rssi} dBm",
                Opacity = .7, TextWrapping = TextWrapping.Wrap });
            row.Children.Add(labels);
            if (shown != null)
            {
                FrameworkElement action;
                if (current != null || !scan.Profiles.ContainsKey(selected))
                    action = new TextBlock { Text = current != null ? "Connected" : "Connect in Windows", VerticalAlignment = VerticalAlignment.Center };
                else
                {
                    var button = new Button { Content = "Switch to " + band, IsEnabled = !busy, VerticalAlignment = VerticalAlignment.Center };
                    button.Click += async (_, _) => await Switch(best);
                    action = button;
                }
                Grid.SetColumn(action, 1);
                row.Children.Add(action);
            }
            bands.Children.Add(new Border { Style = (Style)FindResource("Panel"), Margin = new Thickness(0, 0, 0, 7), Child = row });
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
        status.Text = "Wi-Fi details unavailable";
        detail.Text = error.Message;
    }

    private async Task MonitorBand()
    {
        if (closed || busy || !(keep.IsChecked == true) || !guard.Active || scan == null) return;
        SetBusy(true);
        try
        {
            var snapshot = scan;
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
                        Thread.Sleep(2500);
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
        status.Text = "Switching to " + target.Band;
        detail.Text = "Wi-Fi may briefly disconnect.";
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
                for (int i = 0; i < 24; i++)
                {
                    Thread.Sleep(500);
                    if (StringComparer.OrdinalIgnoreCase.Equals(wlan.Current(target.InterfaceId)?.Bssid, target.Bssid))
                        return "Switched to " + target.Band + ".";
                }
                if (wlan.Current(target.InterfaceId) != null) return "Windows selected another access point.";
                wlan.Connect(target.InterfaceId, profile, null);
                return "Requested a normal connection to the saved network.";
            });
            if (closed) return;
            SetBusy(false);
            await Refresh(false);
            if (!closed && scan?.Connected != null) detail.Text += "  ·  " + result;
        }
        catch (Exception error) { ShowError(error); }
        finally { if (!closed) { SetBusy(false); DrawBands(); } }
    }
}


