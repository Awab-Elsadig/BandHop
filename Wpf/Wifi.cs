using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Xml;

namespace BandHop
{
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
        [StructLayout(LayoutKind.Sequential)]
        private struct NotificationData
        {
            public uint Source;
            public uint Code;
            public Guid InterfaceGuid;
            public uint DataSize;
            public IntPtr Data;
        }
        private delegate void NotificationCallback(ref NotificationData data, IntPtr context);
        [DllImport("wlanapi.dll")]
        private static extern uint WlanRegisterNotification(IntPtr handle, uint source, [MarshalAs(UnmanagedType.Bool)] bool ignoreDuplicate, NotificationCallback callback, IntPtr context, IntPtr reserved, IntPtr previousSource);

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
            if (scan) Scan(adapter);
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
        // Waits for Windows to report that the scan finished instead of guessing how long it takes.
        // Some adapters deny a scan but still have a usable cached access point list.
        private void Scan(Guid adapter)
        {
            const uint sourceNone = 0, sourceAcm = 8, scanComplete = 7, scanFail = 8;
            using (var finished = new ManualResetEventSlim())
            {
                NotificationCallback callback = (ref NotificationData data, IntPtr context) =>
                {
                    if (data.Source == sourceAcm && data.InterfaceGuid == adapter &&
                        (data.Code == scanComplete || data.Code == scanFail)) finished.Set();
                };
                bool listening = WlanRegisterNotification(handle, sourceAcm, false, callback, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) == 0;
                try
                {
                    if (WlanScan(handle, ref adapter, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) != 0) return;
                    if (listening) finished.Wait(4000); // Windows requires drivers to finish within 4 seconds.
                    else Thread.Sleep(1800);
                }
                finally
                {
                    // Unregistering also waits for a callback that is still running.
                    if (listening) WlanRegisterNotification(handle, sourceNone, false, null, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                    GC.KeepAlive(callback);
                }
            }
        }
        internal bool WaitForAccessPoint(Guid adapter, string bssid, int timeoutMs)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                if (String.Equals(Current(adapter)?.Bssid, bssid, StringComparison.OrdinalIgnoreCase)) return true;
                if (clock.ElapsedMilliseconds >= timeoutMs) return false;
                Thread.Sleep(200);
            }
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

        // True while the connection is still on the access point and band we already know about.
        internal bool IsKept(ScanResult last, ConnectionState now)
        {
            if (!Active || now == null || last.Connected == null || last.InterfaceId != adapter) return false;
            return now.Ssid == ssid && last.Points.Any(x => x.Ssid == ssid && x.Band == band &&
                String.Equals(x.Bssid, now.Bssid, StringComparison.OrdinalIgnoreCase));
        }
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


}
