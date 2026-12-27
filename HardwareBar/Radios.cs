using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace HardwareBar
{
    // Call from a worker. Only Set may request consent or change hardware state.
    internal static class Radios
    {
        public sealed class Device
        {
            public string Name;
            public bool Connected;
        }

        // Use the Windows Runtime projection in .NET Framework. No SDK is required.
        static Type Radio
        {
            get { return Type.GetType("Windows.Devices.Radios.Radio, Windows.Devices.Radios, ContentType=WindowsRuntime", true); }
        }

        static object Finish(MethodInfo method, object operation, int timeout)
        {
            var info = Type.GetType("Windows.Foundation.IAsyncInfo, Windows.Foundation, ContentType=WindowsRuntime", true);
            var status = info.GetProperty("Status");
            var timer = Stopwatch.StartNew();
            try
            {
                while (true)
                {
                    string state = status.GetValue(operation, null).ToString();
                    if (state == "Completed")
                        return method.ReturnType.GetMethod("GetResults").Invoke(operation, null);
                    if (state != "Started") return null;
                    if (timer.ElapsedMilliseconds >= timeout)
                    {
                        info.GetMethod("Cancel").Invoke(operation, null);
                        return null;
                    }
                    Thread.Sleep(20);
                }
            }
            finally
            {
                try { info.GetMethod("Close").Invoke(operation, null); }
                catch (TargetInvocationException) { } // A cancelled operation may still be completing.
            }
        }

        static object Find(bool bluetooth, out bool? state)
        {
            state = null;
            Type type = Radio;
            var get = type.GetMethod("GetRadiosAsync");
            var list = Finish(get, get.Invoke(null, null), 4000) as IEnumerable;
            if (list == null) return null;
            foreach (object radio in list)
            {
                string kind = type.GetProperty("Kind").GetValue(radio, null).ToString();
                if (kind != (bluetooth ? "Bluetooth" : "WiFi")) continue;
                string current = type.GetProperty("State").GetValue(radio, null).ToString();
                if (current != "On" && current != "Off") continue;
                state = current == "On";
                return radio;
            }
            return null;
        }

        public static bool? State(bool bluetooth)
        {
            try
            {
                bool? state;
                Find(bluetooth, out state);
                return state;
            }
            catch (Exception) { return null; }
        }

        public static bool Set(bool bluetooth, bool on)
        {
            try
            {
                bool? current;
                object radio = Find(bluetooth, out current);
                if (radio == null) return false;
                if (current == on) return true;

                // Start the possible Windows consent prompt on the UI thread.
                // Complete the operation and all other work on the caller's worker.
                var request = Radio.GetMethod("RequestAccessAsync");
                Form owner = Application.OpenForms.Count > 0 ? Application.OpenForms[0] : null;
                if (owner == null || owner.IsDisposed || !owner.IsHandleCreated || !owner.InvokeRequired)
                    return false;
                var op = owner.Invoke(new Func<object>(() => request.Invoke(null, null)));
                if (!Object.Equals(Convert.ToString(Finish(request, op, 60000)), "Allowed"))
                    return false;
                var change = Radio.GetMethod("SetStateAsync");
                object target = Enum.Parse(change.GetParameters()[0].ParameterType, on ? "On" : "Off");
                object result = Finish(change, change.Invoke(radio, new[] { target }), 8000);
                return Convert.ToString(result) == "Allowed";
            }
            catch (Exception) { return false; }
        }

        public static List<Device> Devices()
        {
            var result = new List<Device>();
            var search = new Search {
                Size = Marshal.SizeOf(typeof(Search)), Authenticated = 1, Remembered = 1,
                Connected = 1, IssueInquiry = 0
            };
            var record = new Record { Size = Marshal.SizeOf(typeof(Record)) };
            var seen = new HashSet<ulong>();
            try
            {
                IntPtr handle = BluetoothFindFirstDevice(ref search, ref record);
                if (handle == IntPtr.Zero || handle == new IntPtr(-1)) return result;
                try
                {
                    do
                    {
                        if (record.Authenticated == 0 && record.Remembered == 0) continue;
                        if (String.IsNullOrWhiteSpace(record.Name) || !seen.Add(record.Address)) continue;
                        result.Add(new Device { Name = record.Name.Trim(), Connected = record.Connected != 0 });
                    } while (BluetoothFindNextDevice(handle, ref record));
                }
                finally { BluetoothFindDeviceClose(handle); }
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            catch (ExternalException) { }
            result.Sort(delegate(Device a, Device b) {
                if (a.Connected != b.Connected) return a.Connected ? -1 : 1;
                return StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name);
            });
            return result;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Search
        {
            public int Size, Authenticated, Remembered, Unknown, Connected, IssueInquiry;
            public byte Timeout;
            public IntPtr LocalRadio;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Record
        {
            public int Size;
            public ulong Address;
            public int Class, Connected, Remembered, Authenticated;
            // Two 16-byte SYSTEMTIME fields.
            public ulong LastSeen1, LastSeen2, LastUsed1, LastUsed2;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)]
            public string Name;
        }

        [DllImport("bthprops.cpl", ExactSpelling = true)]
        static extern IntPtr BluetoothFindFirstDevice(ref Search search, [In, Out] ref Record record);
        [DllImport("bthprops.cpl", ExactSpelling = true)]
        static extern bool BluetoothFindNextDevice(IntPtr handle, [In, Out] ref Record record);
        [DllImport("bthprops.cpl", ExactSpelling = true)]
        static extern bool BluetoothFindDeviceClose(IntPtr handle);
    }
}
