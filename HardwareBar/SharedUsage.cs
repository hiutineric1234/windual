using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace HardwareBar
{
    internal sealed partial class BarTools
    {
        // Null means standalone. An empty list means the sampler is warming up.
        internal Func<List<AppLoad>> SharedUsage;
    }

    internal sealed partial class DesktopLink
    {
        const int StartApps=0x600, StopApps=0x601, UsagePacket=0x57444131;
        const int UsageLimit=1+24*(30+1024);
        [DllImport("user32.dll", EntryPoint="PostMessageW",ExactSpelling=true)]
        static extern bool PostCommand(IntPtr window,int message,IntPtr sender,IntPtr code);
        IntPtr watching;
        int renewAt,freshUntil;
        List<AppLoad> latest;
        static readonly List<AppLoad> warming=new List<AppLoad>();
        internal bool DemandApps(bool wanted)
        {
            var window=wanted && !disposed?DesktopWindow:IntPtr.Zero;
            if(window!=watching)
            {
                if(watching!=IntPtr.Zero && Companion(watching))
                    PostCommand(watching,ToDesktop,Handle,new IntPtr(StopApps));
                watching=IntPtr.Zero;latest=null;
            }
            if(window==IntPtr.Zero)return false;
            int now=Environment.TickCount;
            if(watching==IntPtr.Zero || unchecked(now-renewAt)>=0)
            {
                if(!Companion(window) || !PostCommand(window,ToDesktop,Handle,new IntPtr(StartApps)))
                {
                    watching=IntPtr.Zero;latest=null;return false;
                }
                if(watching==IntPtr.Zero)freshUntil=unchecked(now+4200);
                watching=window;renewAt=unchecked(now+2000);
            }
            // The desktop may be restarting or busy. Let the standalone
            // reader take over if we have not received a fresh sample.
            return unchecked(freshUntil-now)>0;
        }
        List<AppLoad> CurrentApps(){return DemandApps(true)?latest??warming:null;}
        IntPtr ReceiveApps(IntPtr sender,Buffer packet)
        {
            if(watching==IntPtr.Zero || sender!=watching || packet.Size<32 || packet.Size>UsageLimit || packet.Data==IntPtr.Zero)
                return IntPtr.Zero;
            byte[] data=new byte[packet.Size];
            Marshal.Copy(packet.Data,data,0,data.Length);
            var next=DecodeApps(data);
            if(next==null)return IntPtr.Zero;
            latest=next;freshUntil=unchecked(Environment.TickCount+3500);
            return new IntPtr(1);
        }
        // Bounded union of the eight leaders for each of CPU, memory and GPU.
        internal static List<AppLoad> DecodeApps(byte[] data)
        {
            if(data==null || data.Length<32 || data.Length>UsageLimit || data[0]<1 || data[0]>24)return null;
            try
            {
                var utf=new UTF8Encoding(false,true);
                var rows=new List<AppLoad>(data[0]);
                using(var input=new BinaryReader(new MemoryStream(data,false)))
                {
                    int count=input.ReadByte();
                    for(int i=0;i<count;i++)
                    {
                        int length=input.ReadUInt16(),instances=input.ReadInt32();
                        double cpu=input.ReadDouble(),memory=input.ReadDouble(),gpu=input.ReadDouble();
                        if(length<1 || length>1024 || instances<1 || instances>1000000 ||
                            !(cpu==-1 || (cpu>=0 && cpu<=100)) || !(gpu==-1 || (gpu>=0 && gpu<=100)) ||
                            !(memory>=0 && memory<=long.MaxValue))return null;
                        var bytes=input.ReadBytes(length);
                        if(bytes.Length!=length)return null;
                        var name=utf.GetString(bytes);
                        if(String.IsNullOrWhiteSpace(name))return null;
                        foreach(char c in name)if(Char.IsControl(c))return null;
                        rows.Add(new AppLoad{Name=name,Count=instances,Cpu=cpu<0?double.NaN:cpu,
                            Memory=memory,Gpu=gpu<0?double.NaN:gpu});
                    }
                    return input.BaseStream.Position==data.Length?rows:null;
                }
            }
            catch(EndOfStreamException){return null;}
            catch(DecoderFallbackException){return null;}
        }
    }
}
