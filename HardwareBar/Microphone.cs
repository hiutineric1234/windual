using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace HardwareBar
{
    // Capture endpoint controls only. No audio client, stream, or sample buffers.
    internal static class Microphone
    {
        internal sealed class Input
        {
            public string Id, Name;
        }

        internal sealed class Snapshot
        {
            public readonly List<Input> Inputs = new List<Input>();
            public string Id;
            public int Level = -1;
            public bool Muted;
        }

        const int Capture = 1, ConsoleRole = 0, Multimedia = 1;
        const uint Active = 1, ClsctxAll = 23;

        static void Release(object item)
        {
            if (item == null) return;
            try { Marshal.ReleaseComObject(item); }
            catch (Exception) { } // Keep cleaning up after a device disconnect.
        }

        static string Name(IMMDevice input)
        {
            IPropertyStore store = null;
            var value = new PropVariant();
            var key = new PropertyKey {
                Format = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), Id = 14
            };
            try
            {
                if (input.OpenPropertyStore(0, out store) >= 0 &&
                    store.GetValue(ref key, out value) >= 0 && value.Type == 31 &&
                    value.Text != IntPtr.Zero) return Marshal.PtrToStringUni(value.Text);
                return null;
            }
            finally { PropVariantClear(ref value); Release(store); }
        }

        static void ListInputs(IMMDeviceEnumerator devices, List<Input> result)
        {
            IMMDeviceCollection inputs = null;
            try
            {
                uint count;
                if (devices.EnumAudioEndpoints(Capture, Active, out inputs) < 0 ||
                    inputs.GetCount(out count) < 0) return;
                for (uint i = 0; i < count; i++)
                {
                    IMMDevice input = null;
                    try
                    {
                        string id;
                        if (inputs.Item(i, out input) < 0 || input.GetId(out id) < 0 ||
                            String.IsNullOrEmpty(id)) continue;
                        string name = Name(input);
                        result.Add(new Input { Id = id, Name = String.IsNullOrWhiteSpace(name)
                            ? "Input " + (i + 1) : name });
                    }
                    catch (Exception) { }
                    finally { Release(input); }
                }
            }
            finally { Release(inputs); }
        }

        // Keep COM clients on the caller's thread and never cache an unplugged input.
        static bool Use<T>(IMMDevice device, Func<T,bool> action) where T : class
        {
            object control = null;
            try
            {
                Guid iid = typeof(T).GUID;
                return device.Activate(ref iid, ClsctxAll, IntPtr.Zero, out control) >= 0 &&
                       control is T && action((T)control);
            }
            finally { Release(control); }
        }

        static bool DefaultInput(string expectedId, Func<IMMDevice,bool> action, Snapshot snapshot = null)
        {
            IMMDeviceEnumerator devices = null;
            IMMDevice device = null;
            try
            {
                devices = (IMMDeviceEnumerator)new DeviceEnumerator();
                if (snapshot != null) ListInputs(devices, snapshot.Inputs);
                if (devices.GetDefaultAudioEndpoint(Capture, Multimedia, out device) < 0) return false;
                if (snapshot != null || expectedId != null)
                {
                    string id;
                    if (device.GetId(out id) < 0 || String.IsNullOrEmpty(id)) return false;
                    if (expectedId != null && id != expectedId) return false;
                    if (snapshot != null) snapshot.Id = id;
                }
                return action(device);
            }
            catch (Exception) { return false; }
            finally { Release(device); Release(devices); }
        }

        static bool ReadState(out int level, out bool muted, Snapshot snapshot)
        {
            float scalar = 0;
            int flag = 0;
            bool ok = DefaultInput(null, device => Use<IAudioEndpointVolume>(device, v =>
                v.GetMasterVolumeLevelScalar(out scalar) >= 0 && scalar >= 0 && scalar <= 1 &&
                v.GetMute(out flag) >= 0), snapshot);
            level = ok ? (int)Math.Round(scalar * 100f, MidpointRounding.AwayFromZero) : -1;
            muted = ok && flag != 0;
            return ok;
        }

        public static bool Read(out int level, out bool muted)
        {
            return ReadState(out level, out muted, null);
        }

        internal static Snapshot Inspect()
        {
            var state = new Snapshot();
            ReadState(out state.Level, out state.Muted, state);
            return state;
        }

        // Only requested while the panel is visible. Read the Windows meter for
        // the selected endpoint, without opening the mic to make the meter move.
        internal static float Peak(string id)
        {
            float value = 0;
            bool ok = !String.IsNullOrEmpty(id) && DefaultInput(id, device =>
                Use<IAudioMeterInformation>(device, meter => meter.GetPeakValue(out value) >= 0));
            return ok && value >= 0 && value <= 1 ? value : -1;
        }

        internal static bool Set(string id, int level)
        {
            if (String.IsNullOrEmpty(id) || level < 0 || level > 100) return false;
            return DefaultInput(id, device => Use<IAudioEndpointVolume>(device, v =>
                v.SetMasterVolumeLevelScalar(level / 100f, IntPtr.Zero) >= 0));
        }

        public static bool ToggleMute() { return ToggleMute(null); }

        internal static bool ToggleMute(string id)
        {
            return DefaultInput(id, device => Use<IAudioEndpointVolume>(device, v => {
                int flag;
                return v.GetMute(out flag) >= 0 && v.SetMute(flag == 0 ? 1 : 0, IntPtr.Zero) >= 0;
            }));
        }

        // Only choose from active capture endpoints. Leave the independent
        // communications role and all playback endpoints alone.
        internal static bool Select(string id)
        {
            if (String.IsNullOrEmpty(id) || !Inspect().Inputs.Exists(d => d.Id == id)) return false;
            object client = null;
            try
            {
                client = new PolicyClient();
                var policy = (IPolicyConfig)client;
                return policy.SetDefaultEndpoint(id, Multimedia) >= 0 &&
                       policy.SetDefaultEndpoint(id, ConsoleRole) >= 0;
            }
            catch (Exception) { return false; }
            finally { Release(client); }
        }

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        class DeviceEnumerator { }
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int flow, uint mask, out IMMDeviceCollection list);
            [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        }
        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceCollection
        {
            [PreserveSig] int GetCount(out uint count);
            [PreserveSig] int Item(uint index, out IMMDevice device);
        }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid id, uint context, IntPtr parameters,
                                       [MarshalAs(UnmanagedType.IUnknown)] out object control);
            [PreserveSig] int OpenPropertyStore(uint mode, out IPropertyStore store);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        }
        [StructLayout(LayoutKind.Sequential)]
        struct PropertyKey { public Guid Format; public uint Id; }
        [StructLayout(LayoutKind.Explicit, Size = 24)]
        struct PropVariant
        {
            [FieldOffset(0)] public ushort Type;
            [FieldOffset(8)] public IntPtr Text;
        }
        [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVariant value);
        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore
        {
            [PreserveSig] int GetCount(out uint count);
            [PreserveSig] int GetAt(uint index, out PropertyKey key);
            [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
        }
        [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioMeterInformation
        {
            [PreserveSig] int GetPeakValue(out float peak);
        }
        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr callback);
            [PreserveSig] int UnregisterControlChangeNotify(IntPtr callback);
            [PreserveSig] int GetChannelCount(out uint count);
            [PreserveSig] int SetMasterVolumeLevel(float db, IntPtr context);
            [PreserveSig] int SetMasterVolumeLevelScalar(float scalar, IntPtr context);
            [PreserveSig] int GetMasterVolumeLevel(out float db);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float scalar);
            [PreserveSig] int SetChannelVolumeLevel(uint channel, float db, IntPtr context);
            [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float scalar, IntPtr context);
            [PreserveSig] int GetChannelVolumeLevel(uint channel, out float db);
            [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float scalar);
            [PreserveSig] int SetMute(int mute, IntPtr context);
            [PreserveSig] int GetMute(out int mute);
        }
        // Optional Windows audio policy ABI, consistent with AudioDevices.
        [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
        class PolicyClient { }
        [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPolicyConfig
        {
            void Slot1(); void Slot2(); void Slot3(); void Slot4(); void Slot5();
            void Slot6(); void Slot7(); void Slot8(); void Slot9(); void Slot10();
            [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
        }
    }
}
