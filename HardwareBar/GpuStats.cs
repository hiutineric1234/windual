using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace HardwareBar
{
    // Read on the sampling thread. The first sample primes the GPU engine counters.
    internal sealed class GpuStats : IDisposable
    {
        internal bool IncludeApps;
        internal GpuShare[] Shares;
        public string Name = "GPU";
        public double Load = double.NaN, VramUsed = double.NaN, VramTotal = double.NaN;
        public double Temperature = double.NaN, Fan = double.NaN, Clock = double.NaN;

        const double GiB = 1073741824.0;
        readonly PerformanceCounterCategory memory = new PerformanceCounterCategory("GPU Adapter Memory");
        readonly PerformanceCounterCategory engines = new PerformanceCounterCategory("GPU Engine");
        InstanceDataCollection previous;
        string adapter;
        ulong luid;
        int physical;

        public void Sample()
        {
            Shares=null;
            Load = VramUsed = Temperature = Fan = Clock = double.NaN;
            try
            {
                var usage = memory.ReadCategory()["Dedicated Usage"];
                if (usage == null || usage.Count == 0) { previous = null; return; }
                if (adapter == null || !usage.Contains(adapter)) SelectAdapter(usage);
                if (adapter == null) return;
                VramUsed = usage[adapter].RawValue / GiB;
            }
            catch (Exception) { previous = null; return; } // Missing or disabled Windows performance counters.

            try
            {
                var current = engines.ReadCategory()["Utilization Percentage"];
                if (previous != null && current != null) Load = BusiestEngine(current);
                previous = current;
            }
            catch (Exception) { previous = null; }

            try { ReadSensors(); }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
        }

        // DirectX can retain old driver entries. Only consider LUIDs in the live counter set.
        void SelectAdapter(InstanceDataCollection usage)
        {
            previous = null;
            Name = "GPU";
            adapter = null;
            VramTotal = double.NaN;
            long mostUsed = -1;
            foreach (InstanceData item in usage.Values)
            {
                if (item.RawValue <= mostUsed) continue;
                mostUsed = item.RawValue;
                adapter = item.InstanceName;
            }
            try
            {
                using (var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var dx = root.OpenSubKey(@"SOFTWARE\Microsoft\DirectX"))
                {
                    if (dx != null)
                    foreach (var id in dx.GetSubKeyNames())
                    using (var key = dx.OpenSubKey(id))
                    {
                        if (key == null) continue;
                        long value = Convert.ToInt64(key.GetValue("AdapterLuid"));
                        long bytes = Convert.ToInt64(key.GetValue("DedicatedVideoMemory"));
                        string live = String.Format(CultureInfo.InvariantCulture,
                            "luid_0x{0:X8}_0x{1:X8}_phys_0", (uint)(value >> 32), (uint)value);
                        if (!usage.Contains(live) || bytes <= 0 || bytes / GiB <= VramTotal) continue;
                        adapter = live;
                        VramTotal = bytes / GiB;
                        Name = key.GetValue("Description") as string ?? "GPU";
                    }
                }
            }
            catch (Exception) { } // Usage and temperatures still work without registry metadata.
            luid = 0;
            if (adapter == null) return;
            string[] parts = adapter.Split('_');
            if (parts.Length == 5 && parts[1].Length == 10 && parts[2].Length == 10 &&
                Int32.TryParse(parts[4], out physical) && physical >= 0)
                UInt64.TryParse(parts[1].Substring(2) + parts[2].Substring(2),
                    NumberStyles.HexNumber, CultureInfo.InvariantCulture, out luid);
        }

        // Each process has its own instance per GPU engine. Sum process shares for the
        // same hardware engine, then use the busiest engine as in Task Manager.
        double BusiestEngine(InstanceDataCollection current)
        {
            string prefix = "_" + adapter + "_eng_";
            var totals = new Dictionary<string, double>();
            var shares=IncludeApps ? new List<GpuShare>() : null;
            double peak = double.NaN;
            foreach (InstanceData instance in current.Values)
            {
                string id = instance.InstanceName;
                int start = id.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
                if (start < 0) continue;
                start += prefix.Length;
                int end = id.IndexOf('_', start);
                if (end <= start) continue;
                var old = previous[id];
                if (old == null || instance.RawValue < old.RawValue) continue;
                if (double.IsNaN(peak)) peak = 0;
                if (old.RawValue == instance.RawValue) continue;
                double share = CounterSample.Calculate(old.Sample, instance.Sample);
                if (!(share > 0) || double.IsInfinity(share)) continue;
                string engine = id.Substring(start, end - start);
                if(shares!=null)
                {
                    int pid,split=id.IndexOf('_',4);
                    if(split>4 && id.StartsWith("pid_",StringComparison.OrdinalIgnoreCase) &&
                        int.TryParse(id.Substring(4,split-4),out pid))shares.Add(new GpuShare(pid,engine,share));
                }
                double sum;
                totals.TryGetValue(engine, out sum);
                totals[engine] = sum + share;
                peak = Math.Max(peak, sum + share);
            }
            if(shares!=null && !double.IsNaN(peak))Shares=shares.ToArray();
            return Math.Min(100, peak);
        }

        // WDDM 2.4+ d3dkmthk.h. Open per sample to survive adapter restarts.
        // Native structures use 8-byte alignment for their 64-bit frequency fields.
        const int AdapterPerf = 62, AdapterSize = 64, FanOffset = 48, TemperatureOffset = 56;
        const int NodePerf = 61, NodeSize = 56, FrequencyOffset = 8;
        static readonly byte[] Zeros = new byte[AdapterSize];
        [StructLayout(LayoutKind.Sequential)]
        struct Adapter { public uint Low, High, Handle; }
        [StructLayout(LayoutKind.Sequential)]
        struct Query { public uint Handle, Type; public IntPtr Data; public int Size; }
        [DllImport("gdi32.dll")] static extern int D3DKMTOpenAdapterFromLuid(ref Adapter data);
        [DllImport("gdi32.dll")] static extern int D3DKMTQueryAdapterInfo(ref Query query);
        [DllImport("gdi32.dll")] static extern int D3DKMTCloseAdapter(ref uint handle);

        void ReadSensors()
        {
            if (luid == 0) return;
            var a = new Adapter { Low = (uint)luid, High = (uint)(luid >> 32) };
            if (D3DKMTOpenAdapterFromLuid(ref a) != 0) return;
            IntPtr p = IntPtr.Zero;
            try
            {
                p = Marshal.AllocHGlobal(AdapterSize);
                Marshal.Copy(Zeros, 0, p, AdapterSize);
                Marshal.WriteInt32(p, physical);
                var q = new Query { Handle = a.Handle, Type = AdapterPerf, Data = p, Size = AdapterSize };
                if (D3DKMTQueryAdapterInfo(ref q) == 0)
                {
                    int temp = Marshal.ReadInt32(p, TemperatureOffset), rpm = Marshal.ReadInt32(p, FanOffset);
                    if (temp > 0 && temp < 1500) Temperature = temp / 10.0;
                    if (rpm >= 0 && rpm < 30000 && (rpm != 0 || !double.IsNaN(Temperature))) Fan = rpm;
                }
                // The adapter query reports a memory clock. Use the first GPU node for the core clock.
                Marshal.Copy(Zeros, 0, p, NodeSize);
                Marshal.WriteInt32(p, 4, physical);
                q.Type = NodePerf;
                q.Size = NodeSize;
                if (D3DKMTQueryAdapterInfo(ref q) == 0)
                {
                    long hz = Marshal.ReadInt64(p, FrequencyOffset);
                    if (hz > 0 && hz < 20000000000L) Clock = hz / 1000000.0;
                }
            }
            finally
            {
                if (p != IntPtr.Zero) Marshal.FreeHGlobal(p);
                D3DKMTCloseAdapter(ref a.Handle);
            }
        }

        public void Dispose() { previous = null; }
    }
}
