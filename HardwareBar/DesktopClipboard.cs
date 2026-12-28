using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace HardwareBar
{
    internal sealed partial class Controller
    {
        DesktopLink desktopLink;
        bool clipboardRuntime,publishingStyles;
        internal void EnableDesktopLink()
        {
            publishingStyles=true;
            ColorStyles.Publish();
            clipboardRuntime=true;
            Features.Clips.Enable(Config.RememberClips);
            Features.SyncClipPrivacy();
            try{
                desktopLink=new DesktopLink(Features,dispatcher,ExitThread);
                desktopLink.OpenFrequent=OpenFrequentApp;
                desktopLink.AvailableApps=AvailableFrequent;
            }
            catch(System.ComponentModel.Win32Exception){}
        }
    }

    // A single clipboard listener lives in Hardware Bar. Only Luma from this
    // installation can subscribe to its display-ready, memory-only snapshot.
    // Luma returns item IDs, never replacement clipboard data or keystrokes.
    internal sealed partial class DesktopLink : NativeWindow, IDisposable
    {
        const int WM_COPYDATA=0x4a,Request=0x57444351,Response=0x57444352;
        const uint BlockAndAbort=3;
        [StructLayout(LayoutKind.Sequential)]
        struct Buffer {public IntPtr Tag;public int Size;public IntPtr Data;}
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindow(string type,string name);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr w,out int pid);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr SendMessageTimeout(IntPtr window,uint msg,IntPtr sender,ref Buffer packet,uint flags,uint wait,out IntPtr result);

        readonly BarTools tools;
        readonly Control dispatch;
        IntPtr target;
        Guid challenge,key;
        bool dirty,queued,failed,disposed;
        uint copied;
        int errors;
        internal DesktopLink(BarTools features,Control dispatcher,Action exit)
        {
            tools=features;dispatch=dispatcher;quit=exit;
            CreateHandle(new CreateParams{Parent=new IntPtr(-3),Caption="Windual Desktop Link 1"});
            tools.SharedUsage=CurrentApps;
            tools.Clips.Changed+=Changed;
        }
        public void Dispose()
        {
            if(disposed)return;
            disposed=true;
            tools.SharedUsage=null;DemandApps(false);
            tools.Clips.Changed-=Changed;
            Disconnect();
            DestroyHandle();
        }
        void Disconnect()
        {
            target=IntPtr.Zero;dirty=false;
            challenge=key=Guid.Empty;
            errors=0;copied=0;failed=false;
        }
        static bool Companion(IntPtr window)
        {
            if(window==IntPtr.Zero || window!=DesktopWindow)return false;
            int pid;
            if(GetWindowThreadProcessId(window,out pid)==0 || pid<=0)return false;
            try
            {
                using(var other=Process.GetProcessById(pid))
                using(var current=Process.GetCurrentProcess())
                    return other.SessionId==current.SessionId &&
                        String.Equals(other.MainModule.FileName,Windual.DesktopFile,StringComparison.OrdinalIgnoreCase);
            }
            catch(Exception){return false;}
        }
        protected override void WndProc(ref Message m)
        {
            if(m.Msg==FromDesktop){ReceiveCommand(ref m);return;}
            if(m.Msg!=WM_COPYDATA){base.WndProc(ref m);return;}
            m.Result=IntPtr.Zero;
            if(disposed || m.LParam==IntPtr.Zero || !Companion(m.WParam))return;
            var info=(Buffer)Marshal.PtrToStructure(m.LParam,typeof(Buffer));
            if(info.Tag==new IntPtr(SelectionPacket)){m.Result=ReceiveSelection(m.WParam,info);return;}
            if(info.Tag==new IntPtr(SuggestPacket)){m.Result=ReceiveSuggestions(m.WParam,info);return;}
            if(info.Tag==new IntPtr(UsagePacket)){m.Result=ReceiveApps(m.WParam,info);return;}
            if(info.Tag!=new IntPtr(Request) || info.Size!=24 || info.Data==IntPtr.Zero)return;
            var token=new byte[16];
            Marshal.Copy(IntPtr.Add(info.Data,8),token,0,16);
            Guid nonce=new Guid(token);
            int cmd=Marshal.ReadInt32(info.Data);
            uint id=unchecked((uint)Marshal.ReadInt32(info.Data,4));
            if(cmd<0 || cmd>12 || nonce==Guid.Empty || ((cmd==5 || cmd==6)!=(id!=0)))return;
            if(cmd==0)
            {
                Disconnect();target=m.WParam;
                challenge=nonce;key=Guid.NewGuid();
                Queue();
            }
            else
            {
                if(m.WParam!=target || nonce!=key)return;
                if(cmd==10){m.Result=new IntPtr(1);return;}
                if(cmd==8)Disconnect();
                else
                {
                    // Return from the synchronous request before doing work or
                    // replying. This also avoids reentering Luma's paint loop.
                    try{dispatch.BeginInvoke((Action)delegate{if(!disposed && nonce==key)Run(cmd,id);});}
                    catch(InvalidOperationException){return;}
                }
            }
            m.Result=new IntPtr(1);
        }
        void Run(int cmd,uint id)
        {
            var clips=tools.Clips;
            copied=0;failed=false;
            if(cmd==11 || cmd==12)
            {
                if(!clips.Enabled)failed=true;
                else tools.SetClipPrivacy(cmd==11);
            }
            else if(clips.Paused){Queue();return;}
            else if(cmd==1 || cmd==9)failed=!tools.SetClips(true,cmd==1,clips.MaskAll);
            else if(!clips.Enabled){Queue();return;}
            else switch(cmd)
            {
                case 2:tools.SetClips(false,clips.Pictures,clips.MaskAll);break;
                case 3:tools.SetClips(true,!clips.Pictures,clips.MaskAll);break;
                case 4:tools.SetClips(true,clips.Pictures,!clips.MaskAll);break;
                case 5:
                    Guid session=key;
                    clips.Copy(id,ok=>{
                        if(disposed || session!=key || !clips.Enabled || clips.Paused)return;
                        copied=ok?id:0;failed=!ok;Queue();
                    });
                    return;
                case 6:clips.Forget(id);break;
                case 7:clips.Clear();break;
            }
            Queue();
        }
        void Changed()
        {
            copied=0;failed=false;
            Queue();
        }
        void Queue()
        {
            if(disposed || target==IntPtr.Zero)return;
            dirty=true;
            if(queued)return;
            queued=true;
            try{dispatch.BeginInvoke((Action)delegate{queued=false;Poll();});}
            catch(InvalidOperationException){queued=false;}
        }
        internal void Poll()
        {
            if(disposed)return;
            SyncPreferences();
            if(!dirty || target==IntPtr.Zero)return;
            if(!Companion(target)){Disconnect();return;}
            var data=Packet(tools.Clips,tools.Clips.Enabled,challenge,key,copied,failed);
            var pin=GCHandle.Alloc(data,GCHandleType.Pinned);
            try
            {
                var buffer=new Buffer{Tag=new IntPtr(Response),Size=data.Length,Data=pin.AddrOfPinnedObject()};
                IntPtr ack;
                if(SendMessageTimeout(target,WM_COPYDATA,Handle,ref buffer,BlockAndAbort,180,out ack)!=IntPtr.Zero && ack==new IntPtr(1))
                {
                    dirty=false;errors=0;failed=false;copied=0;
                }
                else if(++errors>=4)Disconnect();
            }
            finally{pin.Free();}
        }
        internal static byte[] Packet(ClipHistory clips,bool enabled,Guid challenge,Guid key,uint copied,bool failed)
        {
            using(var stream=new MemoryStream())
            using(var w=new BinaryWriter(stream))
            {
                // Version 2 is a pause notice. It has no row IDs, labels,
                // timestamps, thumbnails or item counts from the private list.
                bool paused=enabled && clips.Paused;
                w.Write(paused?2:1);w.Write(challenge.ToByteArray());w.Write(key.ToByteArray());
                w.Write((enabled?1:0)|(clips.Pictures?2:0)|(clips.MaskAll?4:0)|(failed?8:0));
                if(paused)
                {
                    w.Write(0u);w.Write(0);w.Write(clips.RemainingSeconds);
                    w.Flush();return stream.ToArray();
                }
                w.Write(copied);w.Write(enabled?clips.Entries.Count:0);
                if(enabled)foreach(var row in clips.Entries)
                {
                    var pic=row.Picture;
                    bool hidden=row.Masked(clips.MaskAll);
                    var data=pic!=null?pic.Thumb:hidden?new byte[0]:Encoding.UTF8.GetBytes(row.Preview(false));
                    w.Write(row.Id);w.Write(row.Time.Hour*60+row.Time.Minute);
                    w.Write(pic==null?0:pic.Width);w.Write(pic==null?0:pic.Height);
                    w.Write(pic==null?0:pic.Tw);w.Write(pic==null?0:pic.Th);
                    w.Write(pic!=null?1:hidden?2:0);w.Write(data.Length);
                    w.Write(data);
                }
                w.Flush();
                return stream.ToArray();
            }
        }
    }
}
