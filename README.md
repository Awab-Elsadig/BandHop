# BandHop — Wi-Fi band picker for Windows 11

BandHop shows the 2.4 GHz, 5 GHz and 6 GHz access points behind a Wi-Fi name and lets you switch between them, even when the router gives every band the same name.

![BandHop showing the 2.4, 5 and 6 GHz bands of one network](screenshot.png)

**Quick start:** double-click **Run BandHop.cmd**. The first run builds the app, which needs Windows and the [.NET 11 SDK](https://dotnet.microsoft.com/download).

The current build uses WPF on .NET 11. Run `Run BandHop.cmd /build-only` to restore and publish the x64 app to `Wpf/dist`. The published app uses the installed .NET 11 Desktop Runtime.

## Application icon and taskbar

`BandHop.ico` contains 16, 20, 24, 32, 48, 64, 128 and 256 px versions of the monochrome Wi-Fi icon. `BandHop.png` is the source artwork. The icon is embedded in the EXE and used by the window, and bundled as a WPF resource.

BandHop sets the stable process AppUserModelID `BandHop.Desktop` before creating its window. For a matching Start Menu entry, run this optional command from the BandHop folder in Windows PowerShell:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\Create Start Menu Shortcut.ps1"
```

This builds if necessary and creates a per-user **BandHop** shortcut pointing directly to `Wpf/dist/BandHop.exe`, using its embedded icon and the same AppUserModelID. It needs no administrator rights. Find BandHop in Start and use Windows' **Pin to taskbar** command, or pin the running application. No automatic pinning or unsupported taskbar modifications are used. Keep the app in a stable folder; after moving it, rerun the shortcut script and recreate its pin.

If an existing pin still shows the previous generic icon, unpin that old entry and pin the updated BandHop shortcut. Windows may retain an old Explorer icon temporarily; refreshing Explorer or signing out and back in lets the shell reload it.

For compilation without opening the app, run `"Run BandHop.cmd" /build-only`.

## Usage

1. If you haven't used this Wi-Fi network before, connect to it once with the built-in Windows Wi-Fi menu so Windows saves its profile/password.
2. Launch BandHop. It scans once on opening. Choose a network from the **Network** menu.
3. BandHop shows the individual **2.4 GHz** and **5 GHz** access points even when they share the same network name, with their signal strength. Hover over a band to see its channel, dBm and access point address.
4. Click **Switch** next to the band you want. The app requests the strongest discovered BSSID on that band through the official Windows Native Wi-Fi API, then verifies whether the connection matches. It also supports 6 GHz when detected.
5. Press **Refresh** to rescan, or find your current band highlighted in green.

## Keep the band you select

**Keep selected band** is off each time BandHop opens. After the startup scan, BandHop reads Wi-Fi details when you refresh or switch bands. The connection display shows the last reading.

Turn it on to monitor the current band and keep your selection while BandHop is open. BandHop checks about once a minute. If Windows moves to another band on the same saved network, BandHop requests the strongest access point on your selected band. Roaming between access points on the same band is allowed. Recovery requests are separated by at least 60 seconds and limited to three in ten minutes, after which the preference pauses. Select a band again or toggle the checkbox to retry. Automatic recovery requests may briefly interrupt Wi-Fi.

Changing to another network or adapter pauses the preference. BandHop does not reconnect a disconnected adapter, override airplane mode, or request an unavailable/very weak target (below 20% signal). It keeps the existing connection in those cases. The driver/router can still override a request; this is a best-effort preference rather than a guaranteed hardware band lock.

### Reduce Windows roaming

The optional `Set Windows Roaming.ps1` sets the supported Intel-style **Roaming Aggressiveness** property to **Lowest**, preserving the adapter's band preference so you can choose either band in BandHop. It backs up the original value beside the script and verifies the new setting. It requires an administrator Windows PowerShell window. It never restarts or disables Wi-Fi:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\Set Windows Roaming.ps1"
```

If the driver needs to reload the setting, it takes effect after your next normal Windows reboot; the script leaves the connection alone. To undo it, run the same script as administrator with `-Restore`. With multiple Wi-Fi adapters, specify `-InterfaceGuid "your-adapter-guid"`. Drivers that do not expose a recognized Lowest setting are left unchanged. Lower roaming aggressiveness reduces switching but can keep a weak connection longer.

## Limitations and safety

- Switching temporarily disconnects Wi-Fi. Windows or the router can override the selected BSSID or roam later. BandHop will report what Windows actually connected to. This is **not** a permanent band lock.
- A band must be detected in the scan, and the SSID must already have a saved Wi-Fi profile; the app does not request or store any Wi-Fi passwords.
- Windows 11 can log Wi-Fi scans and access point details in **Privacy & security → Location → Recent activity**. BandHop uses these details to identify bands and access points. Windows can block these reads without location permission. If Windows denies access during monitoring, BandHop turns background checks off.
- No admin permissions normally required for networks saved in your user account; some machine-managed profiles may need elevated permissions.
- If a requested BSSID does not connect, BandHop attempts to restore an ordinary connection using the saved profile. If it cannot, use the Windows Wi-Fi menu.
- For a network with multiple access points on the same band, BandHop uses the strongest currently discovered BSSID (and shows it).
- Interface selection currently defaults to the connected Wi-Fi interface, or the first interface found.
- App is local-only, source included. No telemetry, auto-start, third-party dependencies, or unbounded reconnection loops. The app itself needs no elevation; only the optional Windows roaming script changes an adapter setting and requires administrator rights.

## Code and security

The current interface is in `Wpf/BandWindow.xaml` and `Wpf/BandWindow.xaml.cs` and the Wi-Fi logic is in `Wpf/Wifi.cs`. The build uses `dotnet publish`. The previous WinForms source is in `BandHop.cs`.

The app invokes `WlanEnumInterfaces`, `WlanGetNetworkBssList`, `WlanGetProfileList`, `WlanGetProfile`, `WlanQueryInterface`, `WlanScan`, `WlanConnect`, and `WlanDisconnect` in `wlanapi.dll`.

References:
- https://learn.microsoft.com/en-us/windows/win32/api/wlanapi/nf-wlanapi-wlanconnect
- https://learn.microsoft.com/en-us/windows/win32/api/wlanapi/ns-wlanapi-wlan_connection_parameters
- https://learn.microsoft.com/en-us/windows/win32/api/wlanapi/nf-wlanapi-wlangetnetworkbsslist
- https://learn.microsoft.com/en-us/windows/win32/nativewifi/wi-fi-access-location-changes

MIT license.
