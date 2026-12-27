using System;
using System.Runtime.InteropServices;

namespace HardwareBar
{
    internal static class Volume
    {
        // Keep the Windows SDK vtable order, including methods we skip.
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int flow, uint mask, out IntPtr devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid id, uint context, IntPtr parameters,
                                       out IAudioEndpointVolume volume);
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr callback);
            [PreserveSig] int UnregisterControlChangeNotify(IntPtr callback);
            [PreserveSig] int GetChannelCount(out uint count);
            [PreserveSig] int SetMasterVolumeLevel(float db, IntPtr context);
            [PreserveSig] int SetMasterVolumeLevelScalar(float level, IntPtr context);
            [PreserveSig] int GetMasterVolumeLevel(out float db);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
            [PreserveSig] int SetChannelVolumeLevel(uint channel, float db, IntPtr context);
            [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, IntPtr context);
            [PreserveSig] int GetChannelVolumeLevel(uint channel, out float db);
            [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
            [PreserveSig] int SetMute(int mute, IntPtr context);
            [PreserveSig] int GetMute(out int mute);
        }

        private static void Release(object item)
        {
            if (item == null) return;
            try { Marshal.ReleaseComObject(item); }
            catch (Exception) { } // A disconnected device must not block remaining releases.
        }

        // Reacquire each time to follow changes between speakers and headphones.
        private static bool WithOutput(Func<IAudioEndpointVolume, bool> operation)
        {
            const int Render = 0, Multimedia = 1;
            const uint ClsctxAll = 23;
            IMMDeviceEnumerator devices = null;
            IMMDevice device = null;
            IAudioEndpointVolume output = null;
            try
            {
                devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                if (devices.GetDefaultAudioEndpoint(Render, Multimedia, out device) < 0 ||
                    device == null) return false;
                Guid iid = typeof(IAudioEndpointVolume).GUID;
                if (device.Activate(ref iid, ClsctxAll, IntPtr.Zero, out output) < 0 ||
                    output == null) return false;
                return operation(output);
            }
            catch (Exception) { return false; }
            finally
            {
                Release(output);
                Release(device);
                Release(devices);
            }
        }

        public static bool Read(out int percent, out bool muted)
        {
            float level = 0;
            int mute = 0;
            bool ok = WithOutput(output =>
                output.GetMasterVolumeLevelScalar(out level) >= 0 && level >= 0 && level <= 1 &&
                output.GetMute(out mute) >= 0);
            percent = ok ? (int)Math.Round(level * 100f, MidpointRounding.AwayFromZero) : 0;
            muted = ok && mute != 0;
            return ok;
        }

        public static bool Set(int percent)
        {
            if (percent < 0 || percent > 100) return false;
            return WithOutput(output =>
                output.SetMasterVolumeLevelScalar(percent / 100f, IntPtr.Zero) >= 0);
        }

        public static bool ToggleMute()
        {
            return WithOutput(output =>
            {
                int mute;
                return output.GetMute(out mute) >= 0 &&
                       output.SetMute(mute == 0 ? 1 : 0, IntPtr.Zero) >= 0;
            });
        }
    }
}
