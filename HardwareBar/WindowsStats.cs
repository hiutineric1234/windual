using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace HardwareBar
{
    // Sample and dispose on the same worker. Rate counters need two samples.
    internal sealed class WindowsStats : IDisposable
    {
        public double Cpu { get; private set; }
        public double RamUsed { get; private set; }
        public double RamTotal { get; private set; }
        public double Download { get; private set; }
        public double Upload { get; private set; }
        public double DiskRead { get; private set; }
        public double DiskWrite { get; private set; }

        private ulong lastIdle, lastTotal;
        private long lastTick;
        private Dictionary<string, IPInterfaceStatistics> previous = new Dictionary<string, IPInterfaceStatistics>();
        private IntPtr query, read, write;
        private bool diskStarted, diskReady;

        public WindowsStats()
        {
            Cpu = RamUsed = RamTotal = Download = Upload = DiskRead = DiskWrite = double.NaN;
        }

        public void Sample()
        {
            Cpu = RamUsed = RamTotal = double.NaN;
            ulong idle, kernel, user;
            if (GetSystemTimes(out idle, out kernel, out user))
            {
                // Windows includes idle ticks in kernel time.
                ulong total = kernel + user;
                if (lastTotal != 0 && total > lastTotal && idle >= lastIdle)
                    Cpu = Math.Max(0, 100.0 * (1.0 - (double)(idle - lastIdle) / (total - lastTotal)));
                lastIdle = idle;
                lastTotal = total;
            }

            var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf(typeof(MemoryStatus)) };
            if (GlobalMemoryStatusEx(ref memory) && memory.Total > 0 && memory.Total >= memory.Available)
            {
                const double GiB = 1073741824.0;
                RamTotal = memory.Total / GiB;
                RamUsed = (memory.Total - memory.Available) / GiB;
            }

            SampleNetwork();
            SampleDisk();
        }

        // Some virtual and VPN drivers expose a second copy of the traffic as Ethernet.
        private static readonly Regex VirtualAdapter = new Regex(
            @"virtual|vpn|tunnel|tailscale|wireguard|wintun|hyper-v|vmware|tap-windows|zerotier",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private void SampleNetwork()
        {
            Download = Upload = double.NaN;
            long tick = Stopwatch.GetTimestamp();
            double seconds = (tick - lastTick) / (double)Stopwatch.Frequency;
            var next = new Dictionary<string, IPInterfaceStatistics>();
            NetworkInterface[] adapters;
            try { adapters = NetworkInterface.GetAllNetworkInterfaces(); }
            catch (NetworkInformationException) { previous.Clear(); return; }

            foreach (var adapter in adapters)
            {
                var type = adapter.NetworkInterfaceType;
                if (adapter.OperationalStatus != OperationalStatus.Up ||
                    (type != NetworkInterfaceType.Ethernet && type != NetworkInterfaceType.Wireless80211 &&
                     type != NetworkInterfaceType.GigabitEthernet && type != NetworkInterfaceType.FastEthernetT &&
                     type != NetworkInterfaceType.FastEthernetFx)) continue;
                try
                {
                    if (adapter.GetIPProperties().GatewayAddresses.Count == 0 ||
                        VirtualAdapter.IsMatch(adapter.Description)) continue;
                    var now = adapter.GetIPStatistics();
                    next[adapter.Id] = now;
                    IPInterfaceStatistics old;
                    if (seconds <= 0 || !previous.TryGetValue(adapter.Id, out old)) continue;
                    long received = now.BytesReceived - old.BytesReceived;
                    long sent = now.BytesSent - old.BytesSent;
                    if (received < 0 || sent < 0) continue; // Adapter reconnected or counters reset.
                    if (double.IsNaN(Download)) Download = Upload = 0;
                    Download += received / seconds;
                    Upload += sent / seconds;
                }
                catch (NetworkInformationException) { } // Adapter removed during enumeration.
            }
            previous = next;
            lastTick = tick;
        }

        private void SampleDisk()
        {
            DiskRead = DiskWrite = double.NaN;
            if (!diskStarted)
            {
                diskStarted = true;
                if (PdhOpenQuery(null, IntPtr.Zero, out query) != 0) { query = IntPtr.Zero; return; }
                const string path = @"\PhysicalDisk(_Total)\Disk ";
                if (PdhAddEnglishCounter(query, path + "Read Bytes/sec", IntPtr.Zero, out read) != 0 ||
                    PdhAddEnglishCounter(query, path + "Write Bytes/sec", IntPtr.Zero, out write) != 0)
                {
                    Dispose();
                    return;
                }
            }
            if (query == IntPtr.Zero) return;
            if (PdhCollectQueryData(query) != 0) { diskReady = false; return; }
            if (diskReady)
            {
                DiskRead = ReadCounter(read);
                DiskWrite = ReadCounter(write);
            }
            diskReady = true;
        }

        private static double ReadCounter(IntPtr handle)
        {
            const uint DoubleFormat = 0x200;
            CounterValue value;
            if (PdhGetFormattedCounterValue(handle, DoubleFormat, IntPtr.Zero, out value) != 0 ||
                value.Status > 1 || value.Value < 0) return double.NaN;
            return value.Value;
        }

        public void Dispose()
        {
            if (query != IntPtr.Zero) PdhCloseQuery(query);
            query = IntPtr.Zero;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryStatus
        {
            public uint Length, Load;
            public ulong Total, Available, TotalPage, AvailablePage, TotalVirtual, AvailableVirtual, Extended;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct CounterValue { public uint Status; public double Value; }

        [DllImport("kernel32.dll")]
        private static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);
        [DllImport("kernel32.dll")]
        private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern uint PdhOpenQuery(string source, IntPtr data, out IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr data, out IntPtr counter);
        [DllImport("pdh.dll")]
        private static extern uint PdhCollectQueryData(IntPtr query);
        [DllImport("pdh.dll")]
        private static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, IntPtr type, out CounterValue value);
        [DllImport("pdh.dll")]
        private static extern uint PdhCloseQuery(IntPtr query);
    }
}
