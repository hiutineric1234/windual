using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace HardwareBar
{
    internal static class Monitors
    {
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct Device
        {
            public int Size;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Description;
            public int Flags;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Id;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Key;
        }
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        static extern bool EnumDisplayDevices(string source, int index, ref Device info, int flags);

        // DEVMODEW with the display union. Only dmSize and dmDisplayFrequency are needed.
        [StructLayout(LayoutKind.Explicit,Size=220)]
        struct Mode
        {
            [FieldOffset(68)] internal ushort Size;
            [FieldOffset(184)] internal uint Frequency;
        }
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        static extern bool EnumDisplaySettings(string device,int index,ref Mode mode);
        internal static string Rate(Screen screen)
        {
            var mode=new Mode{Size=(ushort)Marshal.SizeOf(typeof(Mode))};
            return EnumDisplaySettings(screen.DeviceName,-1,ref mode) && mode.Frequency>1?mode.Frequency+" Hz":"—";
        }

        // Follow the monitor across Windows display renumbering.
        public static string Id(Screen screen)
        {
            var d=new Device {Size=Marshal.SizeOf(typeof(Device))};
            if(EnumDisplayDevices(screen.DeviceName,0,ref d,1) && !String.IsNullOrEmpty(d.Id))
                return d.Id;
            return screen.DeviceName;
        }
        public static string Name(Screen screen)
        {
            try {
                string[] id=Id(screen).Split('#');
                if(id.Length>=3)
                {
                    string key=@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Enum\DISPLAY\"+id[1]+@"\"+id[2]+@"\Device Parameters";
                    var edid=Registry.GetValue(key,"EDID",null) as byte[];
                    if(edid!=null && edid.Length>=128)
                    for(int p=54;p<=108;p+=18)
                    {
                        if(edid[p]!=0 || edid[p+1]!=0 || edid[p+3]!=0xfc)continue;
                        string name=Encoding.ASCII.GetString(edid,p+5,13).Trim('\0',' ','\r','\n');
                        if(name.Length>0)return name;
                    }
                }
            } catch { }
            return screen.Bounds.Width+" × "+screen.Bounds.Height;
        }
    }
}
