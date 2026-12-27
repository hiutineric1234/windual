using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace HardwareBar
{
    internal static class Networks
    {
        public sealed class Network
        {
            public string Name, Id, Detail;
            public bool Connected, Saved;
            public int Signal;
            internal Guid Adapter;
            internal string Profile;
        }

        public static string Status = "";
        static readonly object Gate = new object();
        static List<Network> last = new List<Network>();
        const string Restricted = "Windows location access is required for nearby Wi-Fi.";
        const string RadioOff = "Wi-Fi is off.";
        const uint PowerOff = 0x80342002;

        // CheckAccess never asks for permission. Windows 11 24H2+ can prompt on
        // WlanGetAvailableNetworkList itself, so skip that call on any uncertainty.
        static bool CanReadNearby()
        {
            try
            {
                var type = Type.GetType("Windows.Security.Authorization.AppCapabilityAccess.AppCapability, Windows.Security.Authorization.AppCapabilityAccess, ContentType=WindowsRuntime");
                if (type == null) return false;
                var cap = type.GetMethod("Create").Invoke(null, new object[] { "wiFiControl" });
                return type.GetMethod("CheckAccess").Invoke(cap, null).ToString() == "Allowed";
            }
            catch (Exception) { return false; }
        }

        // WlanGetProfileList returns names and flags only. Never read profile XML or keys.
        public static List<Network> List()
        {
            lock (Gate)
            {
                Status = "";
                var rows = new List<Network>();
                WithClient(delegate(IntPtr client) {
                    IntPtr data;
                    uint error = WlanEnumInterfaces(client, IntPtr.Zero, out data);
                    if (error != 0) return error;
                    var adapters = Unpack<AdapterInfo>(data);
                    if (adapters.Count == 0) Status = "No Wi-Fi adapter available.";
                    foreach (var adapter in adapters) AddAdapter(client, adapter, rows);
                    return 0;
                });
                if (rows.Count == 0 && Status == "") Status = "No Wi-Fi networks found.";
                last = rows.OrderByDescending(n => n.Connected).ThenByDescending(n => n.Signal > 0)
                    .ThenByDescending(n => n.Saved).ThenByDescending(n => n.Signal)
                    .ThenBy(n => n.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
                return new List<Network>(last);
            }
        }

        static void AddAdapter(IntPtr client, AdapterInfo adapter, List<Network> rows)
        {
            Guid id = adapter.Id;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            bool connected = false;
            bool off = adapter.State == 0 || IsOff(client, id);
            IntPtr buffer;
            if (off) Status = RadioOff;
            else if (!CanReadNearby()) Status = Restricted;
            else
            {
                // Read Windows' existing list without requesting a new scan.
                uint result = WlanGetAvailableNetworkList(client, ref id, 0, IntPtr.Zero, out buffer);
                if (result != 0) Status = result == 5 ? Restricted : Explain(result);
                else foreach (var n in Unpack<Available>(buffer))
                {
                    int len = Math.Min(32, Math.Max(0, n.Length));
                    bool saved = (n.Flags & 2) != 0 && !String.IsNullOrEmpty(n.Profile);
                    bool active = (n.Flags & 1) != 0;
                    string name = len > 0 ? Encoding.UTF8.GetString(n.Ssid, 0, len) : "";
                    if (String.IsNullOrWhiteSpace(name)) name = saved ? n.Profile : "Hidden network";
                    string key = saved ? "p" + n.Profile : "s" + Convert.ToBase64String(n.Ssid, 0, len) + "/" + n.Auth;
                    if (!seen.Add(key) && !active) continue;
                    string detail = n.Secure != 0 ? "Secured" : "Open";
                    if (active) detail = "Connected";
                    else if (saved) detail = "Saved · " + detail;
                    if (!active && n.Connectable == 0) detail = "Unavailable";
                    rows.Add(new Network { Id = id.ToString("N") + key, Adapter = id, Name = Clean(name),
                        Profile = saved ? n.Profile : null, Connected = active, Saved = saved,
                        Signal = Math.Max(0, Math.Min(100, n.Quality)), Detail = detail });
                    connected |= active;
                }
            }
            // Interface state and real-time quality remain available without location.
            if (adapter.State == 1 && !connected)
                rows.Add(new Network { Id = id.ToString("N") + "c", Adapter = id, Name = "Wi-Fi",
                    Connected = true, Detail = "Connected", Signal = LinkQuality(client, id) });
            uint error = WlanGetProfileList(client, ref id, IntPtr.Zero, out buffer);
            if (error != 0) { if (Status == "") Status = Explain(error); return; }
            foreach (var p in Unpack<ProfileInfo>(buffer))
            {
                if (String.IsNullOrEmpty(p.Name) || !seen.Add("p" + p.Name)) continue;
                rows.Add(new Network { Id = id.ToString("N") + "p" + p.Name, Adapter = id, Name = Clean(p.Name),
                    Saved = true, Profile = p.Name, Detail = off ? "Saved · Wi-Fi off" : "Saved profile" });
            }
        }

        static string Clean(string name)
        {
            return Regex.Replace(name, @"[\p{Cc}\p{Cf}]", " ");
        }

        static bool IsOff(IntPtr client, Guid id)
        {
            int size;
            IntPtr p;
            uint result = WlanQueryInterface(client, ref id, 4, IntPtr.Zero, out size, out p, IntPtr.Zero);
            if (result != 0) return result == PowerOff;
            try
            {
                // WLAN_RADIO_STATE has a count followed by {PHY index, software, hardware}.
                if (size < 16) return false;
                int count = Marshal.ReadInt32(p);
                if (count < 1 || count > 64 || size < 4 + 12 * count) return false;
                for (int i = 0; i < count; i++)
                    if (Marshal.ReadInt32(p, 8 + i * 12) != 2 && Marshal.ReadInt32(p, 12 + i * 12) != 2) return false;
                return true;
            }
            finally { WlanFreeMemory(p); }
        }

        static int LinkQuality(IntPtr client, Guid id)
        {
            int size;
            IntPtr p;
            if (WlanQueryInterface(client, ref id, 19, IntPtr.Zero, out size, out p, IntPtr.Zero) != 0) return 0;
            try { return size < 8 ? 0 : Math.Min(100, Math.Max(0, Marshal.ReadInt32(p, 4))); }
            finally { WlanFreeMemory(p); }
        }

        // Called only from explicit UI actions. Success means the request was
        // accepted, since Windows establishes the connection asynchronously.
        public static bool Connect(string id) { return Change(id, true); }
        public static bool Disconnect(string id) { return Change(id, false); }
        static bool Change(string id, bool connect)
        {
            lock (Gate)
            {
                var item = last.FirstOrDefault(x => x.Id == id && (connect ? x.Saved && !x.Connected : x.Connected));
                if (item == null) { Status = "Refresh the Wi-Fi list first."; return false; }
                Status = "";
                return WithClient(delegate(IntPtr client) {
                    Guid adapter = item.Adapter;
                    if (!connect) return WlanDisconnect(client, ref adapter, IntPtr.Zero);
                    if (IsOff(client, adapter)) return PowerOff;
                    var request = new Connection { Mode = 0, Profile = item.Profile, BssType = 3 };
                    return WlanConnect(client, ref adapter, ref request, IntPtr.Zero);
                });
            }
        }

        static bool WithClient(Func<IntPtr,uint> operation)
        {
            try
            {
                uint version;
                IntPtr client;
                uint error = WlanOpenHandle(2, IntPtr.Zero, out version, out client);
                if (error == 0)
                {
                    try { error = operation(client); }
                    finally { WlanCloseHandle(client, IntPtr.Zero); }
                }
                if (error == 0) return true;
                Status = Explain(error);
            }
            catch (Exception) { Status = "Wi-Fi is unavailable. Open Windows settings."; }
            return false;
        }
        static string Explain(uint error)
        {
            if (error == 5) return "Windows denied Wi-Fi access.";
            if (error == 1062 || error == 1722) return "Windows Wi-Fi service is not running.";
            if (error == PowerOff) return RadioOff;
            return "Wi-Fi unavailable (Windows error " + error + ").";
        }

        public static string Summary()
        {
            try
            {
                // Ask the local routing table about a documentation-only IPv4 address.
                // This performs no DNS query, ping or external connectivity check.
                int primary;
                if (GetBestInterface(0x010200C0, out primary) != 0) primary = -1;
                int best = -1;
                string summary = "No active network";
                foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
                {
                    var type = n.NetworkInterfaceType;
                    bool wifi = type == NetworkInterfaceType.Wireless80211;
                    if (n.OperationalStatus != OperationalStatus.Up || (!wifi && type != NetworkInterfaceType.Ethernet &&
                        type != NetworkInterfaceType.GigabitEthernet && type != NetworkInterfaceType.FastEthernetT &&
                        type != NetworkInterfaceType.FastEthernetFx)) continue;
                    if (Regex.IsMatch(n.Description, "virtual|vpn|tunnel|tailscale|wireguard|wintun|hyper-v|vmware|tap-windows|zerotier", RegexOptions.IgnoreCase)) continue;
                    try
                    {
                        var ip = n.GetIPProperties();
                        var addr = ip.UnicastAddresses.Select(x => x.Address).Where(x => !IPAddress.IsLoopback(x) && !x.IsIPv6LinkLocal)
                            .OrderBy(x => x.AddressFamily == AddressFamily.InterNetwork ? 0 : 1).FirstOrDefault();
                        int score = ip.GatewayAddresses.Count > 0 ? 4 : 0;
                        if (n.Supports(NetworkInterfaceComponent.IPv4) && ip.GetIPv4Properties().Index == primary) score += 8;
                        if (addr != null) score += 2;
                        if (!wifi) score++;
                        if (score <= best) continue;
                        best = score;
                        summary = (wifi ? "Wi-Fi" : "Ethernet") + " · " + (addr == null ? "Connected" : addr.ToString());
                    }
                    catch (NetworkInformationException) { }
                }
                return summary;
            }
            catch (Exception) { return "Network status unavailable"; }
        }

        static List<T> Unpack<T>(IntPtr buffer) where T : struct
        {
            var rows = new List<T>();
            if (buffer == IntPtr.Zero) return rows;
            try
            {
                int count = Marshal.ReadInt32(buffer), stride = Marshal.SizeOf(typeof(T));
                // All three WLAN lists start with DWORD count and DWORD index.
                for (int i = 0; i < count; ++i)
                    rows.Add((T)Marshal.PtrToStructure(IntPtr.Add(buffer, 8 + i * stride), typeof(T)));
                return rows;
            }
            finally { WlanFreeMemory(buffer); }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct AdapterInfo
        {
            public Guid Id;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Description;
            public int State;
        }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct ProfileInfo
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Name;
            public uint Flags;
        }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Available
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Profile;
            public int Length;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] Ssid;
            public int BssType, BssCount, Connectable, Reason, PhyCount;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)] public uint[] PhyTypes;
            public int MorePhy, Quality, Secure, Auth, Cipher, Flags, Reserved;
        }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Connection
        {
            public uint Mode;
            [MarshalAs(UnmanagedType.LPWStr)] public string Profile;
            public IntPtr Ssid, BssidList;
            public uint BssType, Flags;
        }
        [DllImport("iphlpapi.dll")] static extern uint GetBestInterface(uint address, out int index);
        [DllImport("wlanapi.dll")] static extern uint WlanOpenHandle(uint version, IntPtr reserved, out uint negotiated, out IntPtr client);
        [DllImport("wlanapi.dll")] static extern uint WlanCloseHandle(IntPtr client, IntPtr reserved);
        [DllImport("wlanapi.dll")] static extern uint WlanEnumInterfaces(IntPtr client, IntPtr reserved, out IntPtr data);
        [DllImport("wlanapi.dll")] static extern uint WlanGetProfileList(IntPtr client, ref Guid id, IntPtr reserved, out IntPtr data);
        [DllImport("wlanapi.dll")] static extern uint WlanGetAvailableNetworkList(IntPtr client, ref Guid id, uint flags, IntPtr reserved, out IntPtr data);
        [DllImport("wlanapi.dll")] static extern uint WlanQueryInterface(IntPtr client, ref Guid id, int opcode, IntPtr reserved, out int size, out IntPtr data, IntPtr kind);
        [DllImport("wlanapi.dll")] static extern uint WlanConnect(IntPtr client, ref Guid id, ref Connection parameters, IntPtr reserved);
        [DllImport("wlanapi.dll")] static extern uint WlanDisconnect(IntPtr client, ref Guid id, IntPtr reserved);
        [DllImport("wlanapi.dll")] static extern void WlanFreeMemory(IntPtr data);
    }
}
