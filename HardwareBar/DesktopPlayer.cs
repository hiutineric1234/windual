using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace HardwareBar
{
    // Small per-user, session-local bridge to the Luma desktop widget.
    // There are no network or disk files. Playback controls are restricted
    // to previous, play/pause, next and opening the regular Music panel.
    internal sealed class DesktopPlayer : IDisposable
    {
        internal const string MusicEvent=@"Local\Windual_OpenMusic_1";
        const int Magic=0x574d5531, CoverOffset=768, CoverSize=128*128*4;
        readonly BarTools features;
        readonly WindowsPlayer player=new WindowsPlayer();
        readonly Action open;
        Mutex gate;
        MemoryMappedFile file;
        MemoryMappedViewAccessor view;
        MediaList live=new MediaList();
        byte[] cover;
        bool reading,sending,disposed,subscribed;
        int lastRead,serial;
        internal DesktopPlayer(BarTools tools,Action panel,string suffix="")
        {
            features=tools;open=panel;
            try
            {
                using(var user=WindowsIdentity.GetCurrent())
                {
                    var security=new MemoryMappedFileSecurity();
                    security.AddAccessRule(new AccessRule<MemoryMappedFileRights>(user.User,
                        MemoryMappedFileRights.FullControl,AccessControlType.Allow));
                    var lockSecurity=new MutexSecurity();
                    lockSecurity.AddAccessRule(new MutexAccessRule(user.User,MutexRights.FullControl,AccessControlType.Allow));
                    bool created;
                    gate=new Mutex(false,@"Local\Windual_MusicLock_1"+suffix,out created,lockSecurity);
                    file=MemoryMappedFile.CreateNew(@"Local\Windual_Music_1"+suffix,CoverOffset+CoverSize,
                        MemoryMappedFileAccess.ReadWrite,MemoryMappedFileOptions.None,security,HandleInheritability.None);
                    view=file.CreateViewAccessor();
                    view.Write(0,Magic);
                }
            }
            catch(Exception){Dispose();}
        }
        bool Local {get{return features.LocalMode && features.Deck.Files.Count>0;}}
        static byte[] Thumbnail(Bitmap image)
        {
            if(image==null)return null;
            using(var small=new Bitmap(128,128,PixelFormat.Format32bppPArgb))
            {
                using(var g=Graphics.FromImage(small))
                {
                    g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    g.DrawImage(image,0,0,128,128);
                }
                byte[] bytes=new byte[CoverSize];
                var data=small.LockBits(new Rectangle(0,0,128,128),ImageLockMode.ReadOnly,small.PixelFormat);
                try{Marshal.Copy(data.Scan0,bytes,0,bytes.Length);}
                finally{small.UnlockBits(data);}
                return bytes;
            }
        }
        void WriteString(int offset,int limit,string value)
        {
            var bytes=new byte[limit];
            if(!String.IsNullOrEmpty(value))
                Encoding.Unicode.GetBytes(value,0,Math.Min(value.Length,limit/2-1),bytes,0);
            view.WriteArray(offset,bytes,0,limit);
        }
        void Publish(Playing item)
        {
            int flags=item==null?0:1|(item.Active?2:0)|(item.CanPrevious?4:0)|
                (item.CanPause?8:0)|(item.CanNext?16:0);
            view.Write(12,flags);view.Write(16,item==null?0d:item.At);
            view.Write(24,item==null?0d:item.Duration);
            WriteString(32,320,item==null?"":item.Title);
            WriteString(352,240,item==null?"":item.Artist);
            WriteString(592,128,item==null?"":item.Source);
            bool art=item!=null && !Local && cover!=null;
            int wanted=art?serial:0;
            if(view.ReadInt32(720)!=wanted)
            {
                var pixels=art?cover:new byte[CoverSize];
                view.WriteArray(CoverOffset,pixels,0,pixels.Length);
                view.Write(720,wanted);
            }
        }
        bool Enter()
        {
            try{return gate.WaitOne(0);}
            catch(AbandonedMutexException){return true;}
        }
        internal void Poll()
        {
            if(disposed || !Enter())return;
            int command=0;
            Playing item=null;
            int now=Environment.TickCount;
            try
            {
                int requested=view.ReadInt32(4);
                if(requested==0 || unchecked((uint)(now-requested))>2800)
                {
                    if(subscribed)
                    {
                        subscribed=false;live.Dispose();live=new MediaList();cover=null;
                        Publish(null);view.Write(8,0);
                    }
                    return;
                }
                command=view.ReadInt32(8);view.Write(8,0);
                item=Local?features.Deck.Snapshot():live.Selected;
                Publish(item);
            }
            finally{gate.ReleaseMutex();}
            if(command==4)open();
            else if(command>=1 && command<=3 && item!=null && !sending)
            {
                var action=(Transport)(command-1);
                if((command==1 && item.CanPrevious)||(command==2 && item.CanPause)||(command==3 && item.CanNext))
                    Send(item,action);
            }
            bool due=!subscribed || unchecked((uint)(now-lastRead))>=1500;
            subscribed=true;
            if(!Local && !reading && !sending && due)Read();
        }
        async void Read()
        {
            reading=true;lastRead=Environment.TickCount;
            string key=features.MediaKey,prior=live.ArtKey;
            MediaList next=null;
            try
            {
                next=await Task.Run(()=>player.Read(key,prior,true));
                if(disposed || !subscribed || Local || key!=features.MediaKey)return;
                if(next.ArtKey!=prior)
                {
                    cover=Thumbnail(next.Art);serial=serial==Int32.MaxValue?1:serial+1;
                }
                live.Dispose();live=next;next=null;
            }
            catch(Exception){if(!disposed){live.Dispose();live=new MediaList();cover=null;}}
            finally{if(next!=null)next.Dispose();reading=false;}
        }
        async void Send(Playing item,Transport action)
        {
            sending=true;
            try
            {
                if(Local)features.Deck.Send(action,0);
                else await Task.Run(()=>WindowsPlayer.Send(item,action,0));
            }
            catch(Exception){}
            finally{sending=false;lastRead=unchecked(Environment.TickCount-2000);}
        }
        public void Dispose()
        {
            if(disposed)return;disposed=true;
            live.Dispose();cover=null;
            if(view!=null)view.Dispose();
            if(file!=null)file.Dispose();
            if(gate!=null)gate.Dispose();
        }
    }
}
