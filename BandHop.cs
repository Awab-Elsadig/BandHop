// BandHop - lightweight Windows Wi-Fi band/BSSID selector.
// Native Windows WLAN API; .NET Framework WinForms; no third-party dependencies.
// Copyright (c) 2026. MIT license.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml;

namespace BandHop
{
    internal static class Program
    {
        // Keep this stable and in sync with Create Start Menu Shortcut.ps1.
        internal const string AppUserModelId = "BandHop.Desktop";

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        private static extern void SetCurrentProcessExplicitAppUserModelID(string appId);

        [STAThread]
        private static void Main()
        {
            SetCurrentProcessExplicitAppUserModelID(AppUserModelId);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainWindow());
        }
    }

    internal sealed class AccessPoint
    {
        internal Guid InterfaceId;
        internal string Ssid;
        internal string Bssid;
        internal byte[] Mac;
        internal int FrequencyMhz;
        internal int Rssi;
        internal int Signal;
        internal string Band { get { return FrequencyMhz >= 5925 ? "6 GHz" : FrequencyMhz >= 3000 ? "5 GHz" : "2.4 GHz"; } }
        internal int Channel
        {
            get
            {
                if (FrequencyMhz == 2484) return 14;
                if (FrequencyMhz >= 2412 && FrequencyMhz <= 2472) return (FrequencyMhz - 2407) / 5;
                if (FrequencyMhz == 5935) return 2;
                if (FrequencyMhz >= 5955) return (FrequencyMhz - 5950) / 5;
                if (FrequencyMhz >= 5000) return (FrequencyMhz - 5000) / 5;
                return 0;
            }
        }
    }

    internal sealed class ConnectionState
    {
        internal string Ssid;
        internal string Bssid;
        internal string Profile;
        internal int Quality;
    }

    internal sealed class ScanResult
    {
        internal List<AccessPoint> Points = new List<AccessPoint>();
        internal Dictionary<string, string> Profiles = new Dictionary<string, string>(StringComparer.Ordinal);
        internal ConnectionState Connected;
        internal string InterfaceName;
        internal Guid InterfaceId;
    }

    internal sealed class WlanClient : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct SsidBytes
        {
            public uint Length;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] Bytes;
        }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct InterfaceInfo
        {
            public Guid Guid;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Description;
            public int State;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct RateSet
        {
            public uint Length;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 126)] public ushort[] Rates;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct BssEntry
        {
            public SsidBytes Ssid;
            public uint PhyId;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 6)] public byte[] Mac;
            public int BssType;
            public int PhyType;
            public int Rssi;
            public uint Quality;
            public byte InRegDomain;
            public ushort BeaconPeriod;
            public ulong Timestamp;
            public ulong HostTimestamp;
            public ushort Capability;
            public uint CenterFreqKhz;
            public RateSet Rate;
            public uint IeOffset;
            public uint IeSize;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct AssociationAttributes
        {
            public SsidBytes Ssid;
            public int BssType;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 6)] public byte[] Mac;
            public int PhyType;
            public uint PhyIndex;
            public uint Quality;
            public uint RxRate;
            public uint TxRate;
        }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct ConnectionAttributes
        {
            public int State;
            public int ConnectionMode;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string ProfileName;
            public AssociationAttributes Association;
            public byte SecurityEnabled;
            public byte OneXEnabled;
            public int AuthAlgorithm;
            public int CipherAlgorithm;
        }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct ConnectionParameters
        {
            public int Mode;
            [MarshalAs(UnmanagedType.LPWStr)] public string Profile;
            public IntPtr Ssid;
            public IntPtr DesiredBssidList;
            public int BssType;
            public uint Flags;
        }
        [DllImport("wlanapi.dll")]
        private static extern uint WlanOpenHandle(uint clientVersion, IntPtr reserved, out uint negotiatedVersion, out IntPtr handle);
        [DllImport("wlanapi.dll")]
        private static extern uint WlanCloseHandle(IntPtr handle, IntPtr reserved);
        [DllImport("wlanapi.dll")]
        private static extern uint WlanEnumInterfaces(IntPtr handle, IntPtr reserved, out IntPtr list);
        [DllImport("wlanapi.dll")]
        private static extern uint WlanGetNetworkBssList(IntPtr handle, ref Guid interfaceGuid, IntPtr ssid, int bssType, [MarshalAs(UnmanagedType.Bool)] bool securityEnabled, IntPtr reserved, out IntPtr list);
        [DllImport("wlanapi.dll")]
        private static extern uint WlanGetProfileList(IntPtr handle, ref Guid interfaceGuid, IntPtr reserved, out IntPtr list);
        [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)]
        private static extern uint WlanGetProfile(IntPtr handle, ref Guid interfaceGuid, [MarshalAs(UnmanagedType.LPWStr)] string profile, IntPtr reserved, out IntPtr profileXml, ref uint flags, out uint access);
        [DllImport("wlanapi.dll")]
        private static extern uint WlanQueryInterface(IntPtr handle, ref Guid interfaceGuid, int opCode, IntPtr reserved, out uint dataSize, out IntPtr data, IntPtr opcodeType);
        [DllImport("wlanapi.dll")]
        private static extern uint WlanScan(IntPtr handle, ref Guid interfaceGuid, IntPtr ssid, IntPtr ieData, IntPtr reserved);
        [DllImport("wlanapi.dll")]
        private static extern uint WlanConnect(IntPtr handle, ref Guid interfaceGuid, ref ConnectionParameters parameters, IntPtr reserved);
        [DllImport("wlanapi.dll")]
        private static extern uint WlanDisconnect(IntPtr handle, ref Guid interfaceGuid, IntPtr reserved);
        [DllImport("wlanapi.dll")]
        private static extern void WlanFreeMemory(IntPtr ptr);

        private IntPtr handle;
        private static void Check(uint error, string action)
        {
            if (error == 0) return;
            if (error == 5) throw new UnauthorizedAccessException(action + " was denied by Windows. Wi-Fi access point details may require permission in Settings > Privacy & security > Location.");
            throw new InvalidOperationException(action + " failed (Windows error " + error + ").");
        }
        internal WlanClient()
        {
            uint version;
            Check(WlanOpenHandle(2, IntPtr.Zero, out version, out handle), "Starting Wi-Fi service");
        }
        public void Dispose()
        {
            if (handle != IntPtr.Zero) { WlanCloseHandle(handle, IntPtr.Zero); handle = IntPtr.Zero; }
        }
        private static string NameOf(SsidBytes ssid)
        {
            if (ssid.Bytes == null) return "";
            int count = (int)Math.Min(ssid.Length, 32);
            try { return new UTF8Encoding(false, true).GetString(ssid.Bytes, 0, count); }
            catch { return Encoding.Default.GetString(ssid.Bytes, 0, count); }
        }
        private static string MacOf(byte[] bytes)
        {
            return bytes == null ? "" : BitConverter.ToString(bytes).Replace('-', ':');
        }
        internal List<InterfaceInfoWrapper> Interfaces()
        {
            IntPtr p;
            Check(WlanEnumInterfaces(handle, IntPtr.Zero, out p), "Finding Wi-Fi adapters");
            try
            {
                int count = Marshal.ReadInt32(p, 0);
                var results = new List<InterfaceInfoWrapper>();
                int bytes = Marshal.SizeOf(typeof(InterfaceInfo));
                for (int i = 0; i < Math.Min(count, 32); i++)
                {
                    InterfaceInfo item = (InterfaceInfo)Marshal.PtrToStructure(IntPtr.Add(p, 8 + i * bytes), typeof(InterfaceInfo));
                    results.Add(new InterfaceInfoWrapper { Id = item.Guid, Name = item.Description, State = item.State });
                }
                return results;
            }
            finally { WlanFreeMemory(p); }
        }
        internal sealed class InterfaceInfoWrapper { internal Guid Id; internal string Name; internal int State; }
        internal ScanResult Read(Guid adapter, string adapterName, bool scan)
        {
            var result = new ScanResult { InterfaceId = adapter, InterfaceName = adapterName };
            if (scan)
            {
                uint err = WlanScan(handle, ref adapter, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                // Some adapters deny scan, but may still have a usable cached BSS list.
                if (err == 0) Thread.Sleep(1800);
            }
            result.Connected = Current(adapter);
            result.Profiles = GetProfiles(adapter);
            IntPtr list;
            Check(WlanGetNetworkBssList(handle, ref adapter, IntPtr.Zero, 3, false, IntPtr.Zero, out list), "Reading nearby access points");
            try
            {
                uint totalBytes = (uint)Marshal.ReadInt32(list, 0);
                int count = Marshal.ReadInt32(list, 4);
                int itemSize = Marshal.SizeOf(typeof(BssEntry));
                int headerSize = 8;
                if (totalBytes < headerSize || count < 0) throw new InvalidOperationException("Windows returned invalid Wi-Fi scan data.");
                int max = Math.Min(count, 500);
                for (int i = 0; i < max; i++)
                {
                    long offset = headerSize + (long)i * itemSize;
                    if (offset + itemSize > totalBytes) break;
                    BssEntry bss = (BssEntry)Marshal.PtrToStructure(IntPtr.Add(list, (int)offset), typeof(BssEntry));
                    if (bss.BssType != 1 || bss.CenterFreqKhz == 0) continue;
                    string name = NameOf(bss.Ssid);
                    if (String.IsNullOrEmpty(name)) continue;
                    var point = new AccessPoint
                    {
                        InterfaceId = adapter, Ssid = name, Mac = bss.Mac, Bssid = MacOf(bss.Mac),
                        FrequencyMhz = (int)(bss.CenterFreqKhz / 1000), Rssi = bss.Rssi,
                        Signal = (int)Math.Min(bss.Quality, 100)
                    };
                    result.Points.Add(point);
                }
            }
            finally { WlanFreeMemory(list); }
            result.Points = result.Points.GroupBy(x => x.Bssid + "|" + x.Ssid, StringComparer.OrdinalIgnoreCase)
                .Select(x => x.OrderByDescending(y => y.Signal).First()).ToList();
            return result;
        }
        internal Dictionary<string, string> GetProfiles(Guid adapter)
        {
            var profiles = new Dictionary<string, string>(StringComparer.Ordinal);
            IntPtr list;
            Check(WlanGetProfileList(handle, ref adapter, IntPtr.Zero, out list), "Reading saved Wi-Fi profiles");
            try
            {
                int count = Math.Min(Marshal.ReadInt32(list, 0), 300);
                const int profileInfoSize = 516; // WCHAR[256] + DWORD
                for (int i = 0; i < count; i++)
                {
                    IntPtr entry = IntPtr.Add(list, 8 + i * profileInfoSize);
                    string profile = Marshal.PtrToStringUni(entry, 256).TrimEnd('\0');
                    if (String.IsNullOrEmpty(profile)) continue;
                    string ssid = profile;
                    IntPtr xmlPtr = IntPtr.Zero;
                    uint flags = 0, access;
                    if (WlanGetProfile(handle, ref adapter, profile, IntPtr.Zero, out xmlPtr, ref flags, out access) == 0)
                    {
                        try
                        {
                            var doc = new XmlDocument();
                            doc.XmlResolver = null;
                            doc.LoadXml(Marshal.PtrToStringUni(xmlPtr));
                            XmlNode name = doc.SelectSingleNode("//*[local-name()='SSIDConfig']/*[local-name()='SSID']/*[local-name()='name']");
                            if (name != null && !String.IsNullOrEmpty(name.InnerText)) ssid = name.InnerText;
                            else
                            {
                                XmlNode hex = doc.SelectSingleNode("//*[local-name()='SSIDConfig']/*[local-name()='SSID']/*[local-name()='hex']");
                                if (hex != null && hex.InnerText.Length % 2 == 0)
                                {
                                    string h = hex.InnerText;
                                    byte[] bytes = new byte[h.Length / 2];
                                    for (int j = 0; j < bytes.Length; j++) bytes[j] = Convert.ToByte(h.Substring(j * 2, 2), 16);
                                    ssid = Encoding.UTF8.GetString(bytes);
                                }
                            }
                        }
                        catch { /* Corrupt/malformed profile: retain its profile name. */ }
                        finally { if (xmlPtr != IntPtr.Zero) WlanFreeMemory(xmlPtr); }
                    }
                    if (!profiles.ContainsKey(ssid)) profiles[ssid] = profile;
                }
            }
            finally { WlanFreeMemory(list); }
            return profiles;
        }
        internal ConnectionState Current(Guid adapter)
        {
            IntPtr p;
            uint size;
            uint error = WlanQueryInterface(handle, ref adapter, 7, IntPtr.Zero, out size, out p, IntPtr.Zero);
            if (error == 5) Check(error, "Reading the current Wi-Fi connection");
            if (error != 0) return null; // Not currently connected.
            try
            {
                ConnectionAttributes state = (ConnectionAttributes)Marshal.PtrToStructure(p, typeof(ConnectionAttributes));
                if (state.State != 1) return null; // wlan_interface_state_connected
                return new ConnectionState
                {
                    Ssid = NameOf(state.Association.Ssid), Bssid = MacOf(state.Association.Mac),
                    Profile = state.ProfileName, Quality = (int)state.Association.Quality
                };
            }
            finally { WlanFreeMemory(p); }
        }
        internal void Connect(Guid adapter, string profile, byte[] mac)
        {
            // Native DOT11_BSSID_LIST is 20 bytes (includes 2-byte tail padding).
            IntPtr bssidList = IntPtr.Zero;
            try
            {
                if (mac != null)
                {
                    if (mac.Length != 6) throw new ArgumentException("Invalid BSSID.");
                    bssidList = Marshal.AllocHGlobal(20);
                    for (int i = 0; i < 20; i++) Marshal.WriteByte(bssidList, i, 0);
                    Marshal.WriteByte(bssidList, 0, 0x80);   // NDIS_OBJECT_TYPE_DEFAULT
                    Marshal.WriteByte(bssidList, 1, 1);      // revision 1
                    Marshal.WriteInt16(bssidList, 2, 20);    // sizeof(DOT11_BSSID_LIST)
                    Marshal.WriteInt32(bssidList, 4, 1);     // count
                    Marshal.WriteInt32(bssidList, 8, 1);     // capacity
                    Marshal.Copy(mac, 0, IntPtr.Add(bssidList, 12), 6);
                }
                var parameters = new ConnectionParameters
                {
                    Mode = 0, Profile = profile, Ssid = IntPtr.Zero, DesiredBssidList = bssidList,
                    BssType = 1, Flags = 0
                };
                Check(WlanConnect(handle, ref adapter, ref parameters, IntPtr.Zero), "Requesting Wi-Fi connection");
            }
            finally { if (bssidList != IntPtr.Zero) Marshal.FreeHGlobal(bssidList); }
        }
        internal void Disconnect(Guid adapter) { Check(WlanDisconnect(handle, ref adapter, IntPtr.Zero), "Disconnecting Wi-Fi"); }
    }

    // A session-only preference: never follows the user onto another network and
    // never repeatedly disconnects when the router or driver rejects our request.
    internal sealed class BandGuard
    {
        private Guid adapter;
        private string ssid;
        private string band;
        private readonly Queue<DateTime> attempts = new Queue<DateTime>();
        internal bool Active { get { return ssid != null; } }
        internal string Status { get; private set; }

        internal void Arm(AccessPoint point)
        {
            adapter = point.InterfaceId; ssid = point.Ssid; band = point.Band;
            attempts.Clear();
            Status = "Keeping " + band + " for " + ssid + ". Other networks are left alone.";
        }
        internal void Clear(string reason)
        {
            ssid = null; attempts.Clear(); Status = reason;
        }
        internal AccessPoint Evaluate(ScanResult scan, DateTime now)
        {
            if (!Active) return null;
            if (scan.InterfaceId != adapter || (scan.Connected != null && scan.Connected.Ssid != ssid))
            {
                Clear("Band preference paused: you changed networks or adapters.");
                return null;
            }
            // Respect a manual disconnect, airplane mode, or loss of coverage.
            if (scan.Connected == null)
            {
                Status = "Waiting for " + ssid + " to reconnect. No forced connection.";
                return null;
            }
            var current = scan.Points.FirstOrDefault(x => x.Ssid == ssid &&
                String.Equals(x.Bssid, scan.Connected.Bssid, StringComparison.OrdinalIgnoreCase));
            if (current == null)
            {
                Status = "Waiting for the current access point's band information.";
                return null;
            }
            if (current.Band == band)
            {
                Status = "Keeping " + band + " for " + ssid + ". Same-band roaming is allowed.";
                return null;
            }
            while (attempts.Count > 0 && now - attempts.Peek() >= TimeSpan.FromMinutes(10)) attempts.Dequeue();
            if (attempts.Count >= 3)
            {
                Clear("Band preference paused after 3 recovery attempts. Select the band again to retry.");
                return null;
            }
            if (attempts.Count > 0 && now - attempts.Last() < TimeSpan.FromSeconds(60))
            {
                Status = "Windows changed bands. Waiting before another recovery attempt.";
                return null;
            }
            var target = scan.Points.Where(x => x.InterfaceId == adapter && x.Ssid == ssid && x.Band == band)
                .OrderByDescending(x => x.Signal).FirstOrDefault();
            if (target == null || target.Signal < 20 || !scan.Profiles.ContainsKey(ssid))
            {
                Status = "Waiting for a usable " + band + " access point. Keeping the current connection.";
                return null;
            }
            attempts.Enqueue(now);
            Status = "Returning to " + band + " (attempt " + attempts.Count + " of 3 in 10 minutes)...";
            return target;
        }
    }

    internal static class UiShape
    {
        internal static GraphicsPath Rounded(RectangleF rect, float radius)
        {
            float d = Math.Min(radius * 2, Math.Min(rect.Width, rect.Height));
            var path = new GraphicsPath();
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure(); return path;
        }
    }

    internal sealed class SurfacePanel : Panel
    {
        internal Color SurfaceColor = Color.FromArgb(23, 23, 23);
        internal Color BorderColor = Color.FromArgb(42, 42, 42);
        internal SurfacePanel() { DoubleBuffered = true; ResizeRedraw = true; }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            if (Width < 2 || Height < 2) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            float scale = e.Graphics.DpiX / 96f;
            using (var path = UiShape.Rounded(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), 11 * scale))
            using (var fill = new SolidBrush(SurfaceColor))
            using (var line = new Pen(BorderColor)) {
                e.Graphics.FillPath(fill, path); e.Graphics.DrawPath(line, path);
            }
        }
    }

    internal sealed class ModernButton : Button
    {
        private bool hover;
        private bool pressed;
        internal ModernButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0;
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { pressed = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnPaintBackground(PaintEventArgs e) { e.Graphics.Clear(Parent == null ? BackColor : Parent.BackColor); }
        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 2 || Height < 2) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var color = !Enabled ? Color.FromArgb(32, 32, 32) : pressed ? ControlPaint.Dark(BackColor, .12f) : hover ? ControlPaint.Light(BackColor, .12f) : BackColor;
            using (var path = UiShape.Rounded(new RectangleF(1, 1, Width - 2, Height - 2), 7 * e.Graphics.DpiX / 96f))
            using (var fill = new SolidBrush(color)) {
                e.Graphics.FillPath(fill, path);
                Color border = Focused && ShowFocusCues ? Color.White :
                    !Enabled ? Color.FromArgb(42, 42, 42) : hover ? Color.FromArgb(120, 120, 120) : Color.FromArgb(75, 75, 75);
                using (var pen = new Pen(border)) e.Graphics.DrawPath(pen, path);
            }
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle,
                Enabled ? ForeColor : Color.FromArgb(163, 163, 163),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    internal sealed class BandToggle : CheckBox
    {
        internal BandToggle() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); Cursor = Cursors.Hand; }
        protected override void OnCheckedChanged(EventArgs e) { Invalidate(); base.OnCheckedChanged(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            float scale = e.Graphics.DpiX / 96f;
            int w = (int)(36 * scale), h = (int)(20 * scale), y = (Height - h) / 2;
            using (var path = UiShape.Rounded(new RectangleF(0, y, w, h), h / 2f))
            using (var fill = new SolidBrush(Checked ? Color.FromArgb(105, 105, 105) : Color.FromArgb(52, 52, 52)))
            using (var thumb = new SolidBrush(Enabled ? Color.White : Color.LightGray)) {
                e.Graphics.FillPath(fill, path);
                int d = h - (int)(6 * scale);
                e.Graphics.FillEllipse(thumb, Checked ? w - d - 3 * scale : 3 * scale, y + 3 * scale, d, d);
            }
            var text = new Rectangle(w + (int)(12 * scale), 0, Math.Max(0, Width - w - (int)(12 * scale)), Height);
            TextRenderer.DrawText(e.Graphics, Text, Font, text, ForeColor, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics, text, ForeColor, BackColor);
        }
    }

    internal sealed class MainWindow : Form
    {
        private static readonly Color Bg = Color.FromArgb(10, 10, 10);
        private static readonly Color PanelBg = Color.FromArgb(23, 23, 23);
        private static readonly Color PanelHover = Color.FromArgb(40, 40, 40);
        private static readonly Color Ink = Color.FromArgb(250, 250, 250);
        private static readonly Color Muted = Color.FromArgb(163, 163, 163);
        private static readonly Font TextFont = new Font("Segoe UI", 10);
        private readonly Label status;
        private readonly Label subStatus;
        private readonly Label sectionTitle;
        private readonly Button networkPicker;
        private readonly ContextMenuStrip networks;
        private readonly FlowLayoutPanel cards;
        private readonly Button refresh;
        private readonly CheckBox keepBand;
        private readonly Label guardStatus;
        private readonly BandGuard guard = new BandGuard();
        private readonly System.Windows.Forms.Timer watcher;
        private ScanResult scan;
        private string selectedNetwork;
        private bool busy;

        internal MainWindow()
        {
            SuspendLayout();
            Text = "BandHop";
            ClientSize = new Size(446, 445);
            MinimumSize = new Size(425, 474);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Bg; ForeColor = Ink; Font = TextFont;
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            DoubleBuffered = true;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);

            var root = new TableLayoutPanel {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, BackColor = Bg,
                Margin = new Padding(0), Padding = new Padding(14, 10, 14, 12)
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 60));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 80));
            Controls.Add(root);

            var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = new Padding(0, 0, 0, 9), BackColor = Bg };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 36));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 99));
            header.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var mark = new PictureBox { Image = Icon.ToBitmap(), SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(28, 28), Anchor = AnchorStyles.Left, Margin = new Padding(0) };
            var logo = MakeLabel("BandHop", 15, FontStyle.Bold, Ink);
            logo.Dock = DockStyle.Fill; logo.TextAlign = ContentAlignment.MiddleLeft;
            refresh = MakeButton("Refresh", PanelBg, Ink);
            refresh.Dock = DockStyle.Fill; refresh.Margin = new Padding(0, 3, 0, 3);
            refresh.Click += async (s, e) => await RefreshScan(true);
            header.Controls.Add(mark, 0, 0); header.Controls.Add(logo, 1, 0); header.Controls.Add(refresh, 2, 0);
            root.Controls.Add(header, 0, 0);

            var connectionBar = new SurfacePanel { Dock = DockStyle.Fill, BackColor = Bg, Margin = new Padding(0, 0, 0, 8), Padding = new Padding(12, 5, 12, 5) };
            var connectionText = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = new Padding(0), BackColor = PanelBg };
            connectionText.RowStyles.Add(new RowStyle(SizeType.Percent, 54));
            connectionText.RowStyles.Add(new RowStyle(SizeType.Percent, 46));
            status = MakeLabel("Scanning nearby networks", 10, FontStyle.Bold, Ink);
            status.Dock = DockStyle.Fill; status.TextAlign = ContentAlignment.MiddleLeft;
            subStatus = MakeLabel("", 8.5f, FontStyle.Regular, Muted);
            subStatus.Dock = DockStyle.Fill; subStatus.TextAlign = ContentAlignment.MiddleLeft;
            connectionText.Controls.Add(status, 0, 0); connectionText.Controls.Add(subStatus, 0, 1);
            connectionBar.Controls.Add(connectionText); root.Controls.Add(connectionBar, 0, 1);

            var picker = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = new Padding(0, 0, 0, 8), BackColor = Bg };
            picker.RowStyles.Add(new RowStyle(SizeType.Absolute, 21));
            picker.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            sectionTitle = MakeLabel("Network", 9, FontStyle.Bold, Muted);
            sectionTitle.Dock = DockStyle.Fill;
            networks = new ContextMenuStrip {
                ShowImageMargin = false, BackColor = PanelBg, ForeColor = Ink,
                Renderer = new ToolStripProfessionalRenderer(new NetworkMenuColors())
            };
            networkPicker = MakeButton("No networks yet", PanelBg, Ink);
            networkPicker.Dock = DockStyle.Fill;
            networkPicker.Margin = new Padding(0);
            networkPicker.AccessibleName = "Choose Wi-Fi network";
            networkPicker.Enabled = false;
            networkPicker.Click += (s, e) => networks.Show(networkPicker, new Point(0, networkPicker.Height));
            picker.Controls.Add(sectionTitle, 0, 0); picker.Controls.Add(networkPicker, 0, 1);
            root.Controls.Add(picker, 0, 2);

            cards = new FlowLayoutPanel {
                Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false,
                AutoScroll = true, BackColor = Bg, Padding = new Padding(0), Margin = new Padding(0)
            };
            cards.Resize += (s, e) => SizeBandCards();
            root.Controls.Add(cards, 0, 3);

            var footer = new SurfacePanel { Dock = DockStyle.Fill, BackColor = Bg, Margin = new Padding(0, 12, 0, 0), Padding = new Padding(18, 8, 18, 8) };
            var preference = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = new Padding(0), BackColor = PanelBg };
            preference.RowStyles.Add(new RowStyle(SizeType.Absolute, 30)); preference.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            keepBand = new BandToggle {
                Text = "Keep selected band",
                Dock = DockStyle.Fill, AutoSize = false, Margin = new Padding(0),
                ForeColor = Ink, BackColor = PanelBg, Font = new Font("Segoe UI Semibold", 10)
            };
            guardStatus = MakeLabel("Background checks off · Windows logs Wi-Fi reads as location access.", 8.5f, FontStyle.Regular, Muted);
            guardStatus.Dock = DockStyle.Fill; guardStatus.TextAlign = ContentAlignment.MiddleLeft;
            keepBand.CheckedChanged += (s, e) => {
                if (keepBand.Checked) ArmCurrentBand();
                else guard.Clear("Background checks off. Use Refresh for current Wi-Fi details.");
                ShowGuardStatus();
            };
            preference.Controls.Add(keepBand, 0, 0); preference.Controls.Add(guardStatus, 0, 1);
            footer.Controls.Add(preference);
            root.Controls.Add(footer, 0, 4);

            watcher = new System.Windows.Forms.Timer { Interval = 60000 };
            watcher.Tick += async (s, e) => await UpdateConnection();
            Shown += async (s, e) => await RefreshScan(true);
            FormClosed += (s, e) => { watcher.Stop(); watcher.Dispose(); networks.Dispose(); };
            ResumeLayout(true);
        }

        private void ArmCurrentBand()
        {
            var point = scan == null || scan.Connected == null ? null : scan.Points.FirstOrDefault(x =>
                x.Ssid == scan.Connected.Ssid && String.Equals(x.Bssid, scan.Connected.Bssid, StringComparison.OrdinalIgnoreCase));
            if (point != null) guard.Arm(point);
            else guard.Clear("Choose a band to start background checks.");
        }
        private void ShowGuardStatus()
        {
            watcher.Enabled = keepBand.Checked && guard.Active;
            guardStatus.Text = guard.Status ?? "Background checks off. Windows logs Wi-Fi reads as location access.";
        }

        private static Label MakeLabel(string text, float size, FontStyle weight, Color color)
        {
            return new Label { Text = text, Font = new Font("Segoe UI", size, weight), ForeColor = color, BackColor = Color.Transparent, AutoEllipsis = true, Margin = new Padding(0), UseMnemonic = false };
        }
        private static Button MakeButton(string text, Color back, Color fore)
        {
            var button = new ModernButton
            {
                Text = text, Font = new Font("Segoe UI Semibold", 9, FontStyle.Regular), ForeColor = fore,
                BackColor = back, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
                UseVisualStyleBackColor = false
            };
            button.FlatAppearance.BorderSize = 0;
            button.FlatAppearance.MouseOverBackColor = ControlPaint.Light(back);
            return button;
        }
        private async Task RefreshScan(bool fullScan)
        {
            if (busy) return;
            busy = true; refresh.Enabled = false;
            status.Text = "Scanning for Wi-Fi networks...";
            try
            {
                var newScan = await Task.Run(() =>
                {
                    using (var wlan = new WlanClient())
                    {
                        var adapters = wlan.Interfaces();
                        if (adapters.Count == 0) throw new InvalidOperationException("No Wi-Fi adapters detected. Check that Wi-Fi is switched on.");
                        var adapter = adapters.FirstOrDefault(x => x.State == 1) ?? adapters[0];
                        return wlan.Read(adapter.Id, adapter.Name, fullScan);
                    }
                });
                scan = newScan;
                busy = false;
                RenderScan();
                if (keepBand.Checked && !guard.Active) ArmCurrentBand();
                ShowGuardStatus();
            }
            catch (Exception ex)
            {
                if (ex is UnauthorizedAccessException)
                {
                    keepBand.Checked = false;
                    guard.Clear("Windows blocked Wi-Fi details. Background checks are off.");
                    ShowGuardStatus();
                }
                status.Text = "Couldn't read Wi-Fi networks";
                subStatus.Text = ex.Message;
                cards.Controls.Clear();
                var error = MakeLabel(ex.Message, 10, FontStyle.Regular, Muted);
                error.AutoSize = false; error.Size = new Size(Math.Max(1, cards.ClientSize.Width - 18), 82);
                cards.Controls.Add(error);
            }
            finally { refresh.Enabled = true; busy = false; }
        }
        private void RenderScan()
        {
            if (scan == null) return;
            var names = scan.Points.Select(x => x.Ssid).Distinct(StringComparer.Ordinal).ToList();
            names.Sort(StringComparer.CurrentCultureIgnoreCase);
            if (scan.Connected != null && names.Contains(scan.Connected.Ssid))
            {
                names.Remove(scan.Connected.Ssid); names.Insert(0, scan.Connected.Ssid);
            }
            foreach (ToolStripItem item in networks.Items.Cast<ToolStripItem>().ToArray()) item.Dispose();
            networks.Items.Clear();
            foreach (string name in names)
            {
                var item = new ToolStripMenuItem(name.Replace("&", "&&")) { ForeColor = Ink };
                item.Click += (s, e) => {
                    selectedNetwork = name;
                    networkPicker.Text = name + "  ▾";
                    ShowCards();
                };
                networks.Items.Add(item);
            }
            if (!names.Contains(selectedNetwork)) selectedNetwork = names.FirstOrDefault();
            networkPicker.Enabled = selectedNetwork != null;
            networkPicker.Text = selectedNetwork == null ? "No networks found" : selectedNetwork + "  ▾";
            ShowStatus(); ShowCards();
        }
        private void ShowStatus()
        {
            if (scan == null) return;
            var connected = scan.Connected;
            if (connected == null)
            {
                status.Text = "Not connected";
                subStatus.Text = "Wi-Fi adapter: " + scan.InterfaceName + "  |  Choose a saved network below";
                return;
            }
            var point = scan.Points.FirstOrDefault(x => String.Equals(x.Bssid, connected.Bssid, StringComparison.OrdinalIgnoreCase));
            status.Text = "Connected: " + connected.Ssid + (point == null ? "" : "  ·  " + point.Band);
            subStatus.Text = "Signal " + connected.Quality + "%" + (point == null ? "" : "  ·  Channel " + point.Channel) + "  ·  " + connected.Bssid;
        }
        private void ShowCards()
        {
            cards.SuspendLayout();
            foreach (Control card in cards.Controls.Cast<Control>().ToArray()) card.Dispose();
            cards.Controls.Clear();
            if (scan == null || String.IsNullOrEmpty(selectedNetwork))
            {
                cards.ResumeLayout(); return;
            }
            var points = scan.Points.Where(x => x.Ssid == selectedNetwork).ToList();
            string[] bands = { "2.4 GHz", "5 GHz", "6 GHz" };
            foreach (string band in bands)
            {
                var matching = points.Where(x => x.Band == band).OrderByDescending(x => x.Signal).ToList();
                if (band == "6 GHz" && matching.Count == 0) continue;
                cards.Controls.Add(BandCard(band, matching));
            }
            cards.ResumeLayout();
        }
        private float UiScale { get { using (var g = CreateGraphics()) return g.DpiX / 96f; } }

        private void SizeBandCards()
        {
            int width = Math.Max(1, cards.ClientSize.Width - 2);
            foreach (Control card in cards.Controls) card.Width = width;
        }
        private sealed class NetworkMenuColors : ProfessionalColorTable
        {
            public NetworkMenuColors() { UseSystemColors = false; }
            public override Color ToolStripDropDownBackground { get { return PanelBg; } }
            public override Color MenuBorder { get { return Color.FromArgb(65, 65, 65); } }
            public override Color MenuItemBorder { get { return PanelHover; } }
            public override Color MenuItemSelected { get { return PanelHover; } }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // Documented DWM dark frame; the standard Windows caption and resize behavior remain.
            try { int dark = 1; DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int)); }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
        }
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        private Control BandCard(string band, List<AccessPoint> points)
        {
            bool current = scan.Connected != null && points.Any(x => String.Equals(x.Bssid, scan.Connected.Bssid, StringComparison.OrdinalIgnoreCase));
            var surface = new SurfacePanel {
                Width = Math.Max(1, cards.ClientSize.Width - 2), Height = 72,
                BackColor = Bg, Padding = new Padding(12, 7, 10, 7),
                Margin = new Padding(0, 0, 0, 6),
                BorderColor = current ? Color.FromArgb(98, 98, 98) : Color.FromArgb(42, 42, 42)
            };
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, BackColor = PanelBg, Margin = new Padding(0) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 126));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 52));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 48));
            surface.Controls.Add(layout);
            var title = MakeLabel(band, 11, FontStyle.Bold, Ink);
            title.Dock = DockStyle.Fill; title.TextAlign = ContentAlignment.BottomLeft;
            layout.Controls.Add(title, 0, 0);
            var summary = MakeLabel("No access points nearby", 8.5f, FontStyle.Regular, Muted);
            summary.Dock = DockStyle.Fill; summary.TextAlign = ContentAlignment.MiddleLeft;
            layout.Controls.Add(summary, 0, 1);
            if (points.Count > 0)
            {
                AccessPoint best = points[0];
                var shown = current ? points.First(x => String.Equals(x.Bssid, scan.Connected.Bssid, StringComparison.OrdinalIgnoreCase)) : best;
                summary.Text = shown.Signal + "% signal  ·  Channel " + shown.Channel + "  ·  " + shown.Rssi + " dBm";
                bool saved = scan.Profiles.ContainsKey(selectedNetwork);
                if (current || !saved)
                {
                    var state = MakeLabel(current ? "Connected" : "Connect in Windows", 8.5f, FontStyle.Regular, current ? Ink : Muted);
                    state.Dock = DockStyle.Fill; state.TextAlign = ContentAlignment.MiddleCenter;
                    layout.Controls.Add(state, 1, 0); layout.SetRowSpan(state, 2);
                }
                else
                {
                    var action = MakeButton("Switch to " + band, PanelHover, Ink);
                    action.Enabled = !busy;
                    action.Dock = DockStyle.Fill; action.Margin = new Padding(4, 12, 0, 12);
                    action.Click += async (s, e) => await SwitchTo(best);
                    layout.Controls.Add(action, 1, 0); layout.SetRowSpan(action, 2);
                }
            }
            float scale = UiScale;
            int width = surface.Width;
            if (Math.Abs(scale - 1f) > .01f) surface.Scale(new SizeF(scale, scale));
            surface.Width = width;
            return surface;
        }
        private async Task UpdateConnection()
        {
            if (busy || scan == null || !keepBand.Checked || !guard.Active) return;
            busy = true; refresh.Enabled = false; keepBand.Enabled = false;
            bool renderCards = false;
            try
            {
                var snapshot = scan;
                var previous = snapshot.Connected;
                var latest = await Task.Run(() =>
                {
                    using (var wlan = new WlanClient())
                        return wlan.Read(snapshot.InterfaceId, snapshot.InterfaceName, false);
                });
                bool changed = (previous == null) != (latest.Connected == null) ||
                    (previous != null && latest.Connected != null && (previous.Bssid != latest.Connected.Bssid || previous.Ssid != latest.Connected.Ssid));
                scan = latest;
                ShowStatus();
                renderCards = changed;
                bool wasActive = guard.Active;
                var target = guard.Evaluate(scan, DateTime.UtcNow);
                ShowGuardStatus();
                if (wasActive && !guard.Active && keepBand.Checked) {
                    string reason = guard.Status;
                    keepBand.Checked = false;
                    guard.Clear(reason); ShowGuardStatus();
                }
                if (target != null)
                {
                    string profile = scan.Profiles[target.Ssid];
                    scan = await Task.Run(() => {
                        using (var wlan = new WlanClient()) {
                            // Recheck immediately before connecting so a manual network change wins.
                            var current = wlan.Current(target.InterfaceId);
                            if (current != null && current.Ssid == target.Ssid) {
                                // A direct connection request avoids an unconditional disconnect.
                                wlan.Connect(target.InterfaceId, profile, target.Mac);
                                Thread.Sleep(2500);
                            }
                            return wlan.Read(target.InterfaceId, scan.InterfaceName, false);
                        }
                    });
                    ShowStatus(); renderCards = true;
                }
            }
            catch (UnauthorizedAccessException)
            {
                keepBand.Checked = false;
                guard.Clear("Windows blocked Wi-Fi details. Background checks are off.");
                ShowGuardStatus();
            }
            catch { guardStatus.Text = "Could not check or restore the band. Recovery attempts are limited; use Refresh to check Wi-Fi."; }
            finally {
                busy = false; refresh.Enabled = true; keepBand.Enabled = true;
                if (renderCards) ShowCards();
            }
        }
        private async Task SwitchTo(AccessPoint target)
        {
            if (busy || scan == null) return;
            string profile;
            if (!scan.Profiles.TryGetValue(target.Ssid, out profile))
            {
                MessageBox.Show("Connect to this network once using Windows Wi-Fi settings to save its password, then refresh BandHop.", "Saved Wi-Fi profile needed", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (keepBand.Checked) { guard.Arm(target); ShowGuardStatus(); }
            busy = true; refresh.Enabled = false; keepBand.Enabled = false;
            status.Text = "Switching to " + target.Ssid + " · " + target.Band + "...";
            subStatus.Text = "Requesting " + target.Bssid + ". Wi-Fi will briefly disconnect.";
            try
            {
                string outcome = await Task.Run(() =>
                {
                    using (var wlan = new WlanClient())
                    {
                        var current = wlan.Current(target.InterfaceId);
                        if (current != null && String.Equals(current.Bssid, target.Bssid, StringComparison.OrdinalIgnoreCase))
                            return "Already connected to the selected access point.";
                        if (current != null) { wlan.Disconnect(target.InterfaceId); Thread.Sleep(350); }
                        try { wlan.Connect(target.InterfaceId, profile, target.Mac); }
                        catch
                        {
                            // Restore the saved network if Windows rejects the targeted connection.
                            try { wlan.Connect(target.InterfaceId, profile, null); } catch { }
                            throw;
                        }
                        var until = DateTime.UtcNow.AddSeconds(12);
                        while (DateTime.UtcNow < until)
                        {
                            Thread.Sleep(500);
                            var state = wlan.Current(target.InterfaceId);
                            if (state != null && String.Equals(state.Bssid, target.Bssid, StringComparison.OrdinalIgnoreCase))
                                return "Connected to the requested " + target.Band + " access point.";
                        }
                        var final = wlan.Current(target.InterfaceId);
                        if (final != null)
                        {
                            if (final.Ssid == target.Ssid)
                                return "Windows connected to " + target.Ssid + " but chose a different access point (" + final.Bssid + "). It may have overridden your selection.";
                            return "Windows connected to another Wi-Fi network (" + final.Ssid + ") instead.";
                        }
                        // Restore a normal connection using the original saved profile rather than leaving Wi-Fi disconnected.
                        wlan.Connect(target.InterfaceId, profile, null);
                        return "The chosen access point did not connect. Requested a normal connection to the saved Wi-Fi profile instead. Please check Windows Wi-Fi.";
                    }
                });
                MessageBox.Show(outcome, "BandHop", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message + "\n\nYou can reconnect normally using the Windows Wi-Fi menu.", "BandHop: connection error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                busy = false; refresh.Enabled = true; keepBand.Enabled = true;
            }
            // The built-in .NET Framework C# compiler on Windows 11 may use
            // C# 5, which does not allow 'await' inside a finally block.
            await RefreshScan(false);
        }
    }
}
