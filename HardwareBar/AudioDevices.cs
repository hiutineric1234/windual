using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace HardwareBar
{
    internal static class AudioDevices
    {
        public sealed class Device
        {
            public string Name, Id;
            public bool Current;
        }

        public sealed class Channel
        {
            public string Name, Id;
            public int Level;
            public bool Muted;
        }

        private const int Render = 0, ConsoleRole = 0, Multimedia = 1;
        private const uint Active = 1, ClsctxAll = 23;

        private static void Release(object instance)
        {
            if (instance == null) return;
            try { Marshal.ReleaseComObject(instance); }
            catch (Exception) { } // Endpoint removal must not interrupt the remaining cleanup.
        }

        private static string FriendlyName(IMMDevice endpoint)
        {
            IPropertyStore store = null;
            var value = new PropVariant();
            try
            {
                var key = new PropertyKey {
                    Format = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), Id = 14
                };
                if (endpoint.OpenPropertyStore(0, out store) >= 0 &&
                    store.GetValue(ref key, out value) >= 0 && value.Type == 31 &&
                    value.Text != IntPtr.Zero)
                    return Marshal.PtrToStringUni(value.Text);
                return null;
            }
            finally
            {
                PropVariantClear(ref value);
                Release(store);
            }
        }

        public static List<Device> Outputs()
        {
            var result = new List<Device>();
            IMMDeviceEnumerator devices = null;
            IMMDeviceCollection outputs = null;
            IMMDevice current = null;
            try
            {
                devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                string defaultId = null;
                if (devices.GetDefaultAudioEndpoint(Render, Multimedia, out current) >= 0)
                    current.GetId(out defaultId);
                uint count;
                if (devices.EnumAudioEndpoints(Render, Active, out outputs) < 0 ||
                    outputs.GetCount(out count) < 0) return result;
                for (uint i = 0; i < count; i++)
                {
                    IMMDevice item = null;
                    try
                    {
                        string id;
                        if (outputs.Item(i, out item) < 0 || item.GetId(out id) < 0 ||
                            String.IsNullOrEmpty(id)) continue;
                        var name = FriendlyName(item);
                        result.Add(new Device {
                            Id = id, Current = id == defaultId,
                            Name = String.IsNullOrWhiteSpace(name) ? "Output " + (i + 1) : name
                        });
                    }
                    catch (Exception) { } // The device may have been unplugged.
                    finally { Release(item); }
                }
            }
            catch (Exception) { }
            finally { Release(current); Release(outputs); Release(devices); }
            return result;
        }

        // Windows exposes no public desktop Core Audio setter. These optional
        // policy interfaces can be unavailable. Never target communications.
        public static bool Select(string id)
        {
            if (String.IsNullOrEmpty(id) || !Outputs().Exists(d => d.Id == id)) return false;
            object client = null;
            try
            {
                try { client = new PolicyClient(); }
                catch (COMException) { }
                var policy = client as IPolicyConfig;
                if (policy != null)
                    return policy.SetDefaultEndpoint(id, Multimedia) >= 0 &&
                           policy.SetDefaultEndpoint(id, ConsoleRole) >= 0;
                Release(client);
                client = null;
                client = new VistaClient();
                var vista = (IPolicyConfigVista)client;
                return vista.SetDefaultEndpoint(id, Multimedia) >= 0 &&
                       vista.SetDefaultEndpoint(id, ConsoleRole) >= 0;
            }
            catch (Exception) { return false; }
            finally { Release(client); }
        }

        [DllImport("kernel32.dll")]
        private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int pid);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern bool QueryFullProcessImageName(SafeProcessHandle process, uint flags,
                                                               StringBuilder name, ref int length);

        private static string SessionName(IAudioSessionControl2 session)
        {
            if (session.IsSystemSoundsSession() == 0) return "System sounds";
            string name;
            if (session.GetDisplayName(out name) >= 0 && !String.IsNullOrWhiteSpace(name) &&
                !name.StartsWith("@", StringComparison.Ordinal)) return name.Trim();
            int pid;
            if (session.GetProcessId(out pid) >= 0 && pid > 0)
            {
                // Ask only for the session owner's image name. Process.ProcessName
                // on .NET Framework would snapshot every process for every row.
                using (var process = OpenProcess(0x1000, false, pid))
                {
                    var path = new StringBuilder(1024);
                    int length = path.Capacity;
                    if (!process.IsInvalid && QueryFullProcessImageName(process, 0, path, ref length))
                        return Path.GetFileNameWithoutExtension(path.ToString());
                }
                return "Audio session " + pid;
            }
            return "Audio session";
        }

        // A snapshot contains only strings and values. Reopen the endpoint on each
        // action and match its opaque instance ID so a stale slider cannot affect
        // a different application after a session ends or the user switches output.
        private static bool Visit(string target, Func<string, IAudioSessionControl2, ISimpleAudioVolume, bool> visit)
        {
            IMMDeviceEnumerator devices = null;
            IMMDevice endpoint = null;
            IAudioSessionManager2 manager = null;
            IAudioSessionEnumerator sessions = null;
            try
            {
                devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                Guid iid = typeof(IAudioSessionManager2).GUID;
                int count;
                if (devices.GetDefaultAudioEndpoint(Render, Multimedia, out endpoint) < 0 ||
                    endpoint.Activate(ref iid, ClsctxAll, IntPtr.Zero, out manager) < 0 ||
                    manager.GetSessionEnumerator(out sessions) < 0 ||
                    sessions.GetCount(out count) < 0) return false;
                for (int i = 0; i < count; i++)
                {
                    object session = null;
                    try
                    {
                        if (sessions.GetSession(i, out session) < 0) continue;
                        var control = session as IAudioSessionControl2;
                        string id;
                        int state;
                        if (control == null || control.GetState(out state) < 0 || state == 2 ||
                            control.GetSessionInstanceIdentifier(out id) < 0 || String.IsNullOrEmpty(id) ||
                            (target != null && id != target)) continue;
                        var volume = session as ISimpleAudioVolume;
                        if (volume == null) continue;
                        bool ok = visit(id, control, volume);
                        if (target != null) return ok;
                    }
                    catch (Exception) { } // One session may expire during enumeration.
                    finally { Release(session); } // Both interface casts share the same RCW.
                }
            }
            catch (Exception) { return false; }
            finally { Release(sessions); Release(manager); Release(endpoint); Release(devices); }
            return target == null;
        }

        public static List<Channel> Mixer()
        {
            var channels = new List<Channel>();
            Visit(null, delegate(string id, IAudioSessionControl2 session, ISimpleAudioVolume volume)
            {
                float level;
                int muted;
                if (volume.GetMasterVolume(out level) < 0 || !(level >= 0 && level <= 1) ||
                    volume.GetMute(out muted) < 0) return false;
                channels.Add(new Channel {
                    Name = SessionName(session), Id = id, Muted = muted != 0,
                    Level = (int)Math.Round(level * 100f, MidpointRounding.AwayFromZero)
                });
                return true;
            });
            channels.Sort(delegate(Channel a, Channel b) {
                int order = StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name);
                return order != 0 ? order : StringComparer.Ordinal.Compare(a.Id, b.Id);
            });
            return channels;
        }

        public static bool SetLevel(string id, int percent)
        {
            if (String.IsNullOrEmpty(id) || percent < 0 || percent > 100) return false;
            return Visit(id, (key, control, volume) =>
                volume.SetMasterVolume(percent / 100f, IntPtr.Zero) >= 0);
        }

        public static bool ToggleMute(string id)
        {
            if (String.IsNullOrEmpty(id)) return false;
            return Visit(id, (key, control, volume) => {
                int mute;
                return volume.GetMute(out mute) >= 0 &&
                       volume.SetMute(mute == 0 ? 1 : 0, IntPtr.Zero) >= 0;
            });
        }

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int flow, uint mask, out IMMDeviceCollection list);
            [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceCollection
        {
            [PreserveSig] int GetCount(out uint count);
            [PreserveSig] int Item(uint index, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid id, uint context, IntPtr parameters, out IAudioSessionManager2 manager);
            [PreserveSig] int OpenPropertyStore(uint mode, out IPropertyStore store);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PropertyKey { public Guid Format; public uint Id; }

        [StructLayout(LayoutKind.Explicit, Size = 24)]
        private struct PropVariant
        {
            [FieldOffset(0)] public ushort Type;
            [FieldOffset(8)] public IntPtr Text;
        }

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PropVariant value);

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            [PreserveSig] int GetCount(out uint count);
            [PreserveSig] int GetAt(uint index, out PropertyKey key);
            [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
        }

        [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionManager2
        {
            [PreserveSig] int GetAudioSessionControl(IntPtr id, uint flags, out IntPtr control);
            [PreserveSig] int GetSimpleAudioVolume(IntPtr id, uint flags, out IntPtr volume);
            [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
        }

        [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionEnumerator
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
        }

        [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionControl2
        {
            [PreserveSig] int GetState(out int state);
            [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
            [PreserveSig] int SetDisplayName(IntPtr name, IntPtr context);
            [PreserveSig] int GetIconPath(out IntPtr path);
            [PreserveSig] int SetIconPath(IntPtr path, IntPtr context);
            [PreserveSig] int GetGroupingParam(out Guid group);
            [PreserveSig] int SetGroupingParam(ref Guid group, IntPtr context);
            [PreserveSig] int RegisterAudioSessionNotification(IntPtr callback);
            [PreserveSig] int UnregisterAudioSessionNotification(IntPtr callback);
            [PreserveSig] int GetSessionIdentifier(out IntPtr id);
            [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
            [PreserveSig] int GetProcessId(out int pid);
            [PreserveSig] int IsSystemSoundsSession();
        }

        [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ISimpleAudioVolume
        {
            [PreserveSig] int SetMasterVolume(float value, IntPtr context);
            [PreserveSig] int GetMasterVolume(out float value);
            [PreserveSig] int SetMute(int muted, IntPtr context);
            [PreserveSig] int GetMute(out int muted);
        }

        [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
        private class PolicyClient { }
        [ComImport, Guid("294935CE-F637-4E7C-A41B-AB255460B862")]
        private class VistaClient { }

        // Unused slots preserve the position of SetDefaultEndpoint in each ABI.
        [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPolicyConfig
        {
            void Slot1(); void Slot2(); void Slot3(); void Slot4(); void Slot5();
            void Slot6(); void Slot7(); void Slot8(); void Slot9(); void Slot10();
            [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
        }

        [ComImport, Guid("568B9108-44BF-40B4-9006-86AFE5B5A620"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPolicyConfigVista
        {
            void Slot1(); void Slot2(); void Slot3(); void Slot4(); void Slot5();
            void Slot6(); void Slot7(); void Slot8(); void Slot9();
            [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
        }
    }
}
