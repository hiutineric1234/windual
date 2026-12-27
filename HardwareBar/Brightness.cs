using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace HardwareBar
{
    // The DDC bus is slow. Workers share a lock per physical display, including
    // between an old popup winding down and a new one on the same screen.
    internal static partial class Brightness
    {
        static readonly ConcurrentDictionary<string,object> Gates =
            new ConcurrentDictionary<string,object>(StringComparer.OrdinalIgnoreCase);
        const uint BrightnessFlag=2, ContrastFlag=4;

        public static bool Read(IntPtr monitor,out int percent)
        {
            return new Channel(monitor).Read(out percent);
        }
        public static bool Set(IntPtr monitor,int percent)
        {
            return new Channel(monitor).Set(percent);
        }

        internal sealed partial class Channel
        {
            readonly IntPtr monitor;
            readonly Screen screen;
            readonly string identity;
            readonly object gate;
            uint? flags;
            public Channel(IntPtr monitor)
            {
                this.monitor=monitor;
                foreach(var candidate in Screen.AllScreens)
                    if(Host.Monitor(candidate)==monitor) { screen=candidate;break; }
                identity=screen==null?"":Monitors.Id(screen);
                gate=Gates.GetOrAdd(identity,key=>new object());
            }

            bool SameTarget()
            {
                uint count;
                return monitor!=IntPtr.Zero && screen!=null && Host.Monitor(screen)==monitor &&
                    String.Equals(Monitors.Id(screen),identity,StringComparison.OrdinalIgnoreCase) &&
                    GetNumberOfPhysicalMonitorsFromHMONITOR(monitor,out count) && count==1;
            }
            bool Access(Func<IntPtr,bool> work,Func<bool> active)
            {
                lock(gate)
                {
                    try
                    {
                        PhysicalMonitor device;
                        // The handle value zero can be valid. Use the DXVA2 result.
                        if(!active() || !SameTarget() ||
                            !GetPhysicalMonitorsFromHMONITOR(monitor,1,out device)) return false;
                        try { return work(device.Handle); }
                        finally { DestroyPhysicalMonitor(device.Handle); }
                    }
                    catch(DllNotFoundException) { return false; }
                    catch(EntryPointNotFoundException) { return false; }
                    catch(ExternalException) { return false; }
                }
            }
            bool LoadFlags(IntPtr h)
            {
                if(flags.HasValue) return true;
                uint supported,colors;
                if(!GetMonitorCapabilities(h,out supported,out colors))return false;
                flags=supported;
                return true;
            }
            bool Range(IntPtr h,bool contrast,out uint min,out uint value,out uint max)
            {
                min=value=max=0;
                return LoadFlags(h) && (flags.Value & (contrast?ContrastFlag:BrightnessFlag))!=0 &&
                    (contrast?GetMonitorContrast(h,out min,out value,out max):GetMonitorBrightness(h,out min,out value,out max)) &&
                    max>min && value>=min && value<=max;
            }
            static int Percent(uint min,uint value,uint max)
            {
                return (int)(((value-min)*100UL+(max-min)/2)/(max-min));
            }
            public bool Read(out int percent)
            {
                int contrast;
                ReadLevels(out percent,out contrast,()=>true);
                return percent>=0;
            }
            public void ReadLevels(out int brightness,out int contrast,Func<bool> active)
            {
                int b=-1,c=-1;
                Access(h=>{
                    uint min,value,max;
                    if(!LoadFlags(h) || !active())return false;
                    if(Range(h,false,out min,out value,out max)) b=Percent(min,value,max);
                    if(active() && Range(h,true,out min,out value,out max)) c=Percent(min,value,max);
                    return true;
                },active);
                brightness=b; contrast=c;
            }
            public bool Set(int percent) { return SetLevel(false,percent,()=>true); }
            public bool SetLevel(bool contrast,int percent,Func<bool> active)
            {
                percent=Math.Max(0,Math.Min(100,percent));
                return Access(h=>{
                    uint min,value,max;
                    if(!Range(h,contrast,out min,out value,out max))return false;
                    uint target=min+(uint)(((ulong)(max-min)*(uint)percent+50)/100);
                    if(value==target || Percent(min,value,max)==percent)return true;
                    if(!SameTarget() || !active())return false;
                    return contrast?SetMonitorContrast(h,target):SetMonitorBrightness(h,target);
                },active);
            }
        }

        [StructLayout(LayoutKind.Sequential, Pack=1,CharSet=CharSet.Unicode)]
        struct PhysicalMonitor
        {
            public IntPtr Handle;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] public string Description;
        }
        [DllImport("dxva2.dll")]
        static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr monitor,out uint count);
        [DllImport("dxva2.dll")]
        static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr monitor,uint count,out PhysicalMonitor device);
        [DllImport("dxva2.dll")]
        static extern bool DestroyPhysicalMonitor(IntPtr handle);
        [DllImport("dxva2.dll")]
        static extern bool GetMonitorCapabilities(IntPtr handle,out uint capabilities,out uint colors);
        [DllImport("dxva2.dll")]
        static extern bool GetMonitorBrightness(IntPtr handle,out uint min,out uint value,out uint max);
        [DllImport("dxva2.dll")]
        static extern bool SetMonitorBrightness(IntPtr handle,uint value);
        [DllImport("dxva2.dll")]
        static extern bool GetMonitorContrast(IntPtr handle,out uint min,out uint value,out uint max);
        [DllImport("dxva2.dll")]
        static extern bool SetMonitorContrast(IntPtr handle,uint value);
    }
}
