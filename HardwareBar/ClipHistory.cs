using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace HardwareBar
{
    // Never load the clipboard on startup, persist its contents, or synthesize paste keys.
    internal sealed class ClipHistory : NativeWindow, IDisposable
    {
        const int WM_CLIPBOARDUPDATE=0x031D,MaxLength=16384;
        [DllImport("user32.dll")] static extern bool AddClipboardFormatListener(IntPtr window);
        [DllImport("user32.dll")] static extern bool RemoveClipboardFormatListener(IntPtr window);
        [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr owner);
        [DllImport("user32.dll")] static extern bool CloseClipboard();
        [DllImport("user32.dll")] static extern bool IsClipboardFormatAvailable(uint format);
        [DllImport("user32.dll")] static extern IntPtr GetClipboardData(uint format);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern uint RegisterClipboardFormat(string name);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr data);
        [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr data);
        [DllImport("kernel32.dll")] static extern UIntPtr GlobalSize(IntPtr data);
        public bool Enabled {get;private set;}
        public readonly List<string> Entries=new List<string>();
        public event Action Changed;
        uint last;
        int version;
        bool pending,reading;
        SynchronizationContext ui;
        public bool Enable(bool on)
        {
            if(Enabled==on)return true;
            if(!on)
            {
                Enabled=false;
                RemoveClipboardFormatListener(Handle);
                DestroyHandle();Clear();return true;
            }
            try
            {
                ui=SynchronizationContext.Current;
                if(ui==null)return false;
                CreateHandle(new CreateParams{Parent=new IntPtr(-3),Caption="Hardware Bar clipboard"});
                last=GetClipboardSequenceNumber();
                Enabled=AddClipboardFormatListener(Handle);
                if(!Enabled)DestroyHandle();
            }
            catch(Exception){if(Handle!=IntPtr.Zero)DestroyHandle();Enabled=false;}
            return Enabled;
        }
        public void Dispose(){Enable(false);}
        public void Clear()
        {
            version++;pending=false;Entries.Clear();
            Notify();
        }
        void Notify(){if(Changed!=null)Changed();}
        internal void Remember(string s)
        {
            if(String.IsNullOrWhiteSpace(s) || s.Length>MaxLength)return;
            Entries.Remove(s);Entries.Insert(0,s);
            if(Entries.Count>20)Entries.RemoveAt(20);
            Notify();
        }
        public void Forget(string s){Entries.Remove(s);Notify();}
        protected override void WndProc(ref Message m)
        {
            if(m.Msg==WM_CLIPBOARDUPDATE && Enabled)
            {
                uint seq=GetClipboardSequenceNumber();
                if(last!=seq)
                {
                    last=seq;
                    if(reading)pending=true;else ReadLatest();
                }
            }
            base.WndProc(ref m);
        }
        void ReadLatest()
        {
            int captured=version;
            uint seq=last;
            reading=true;pending=false;
            ThreadPool.QueueUserWorkItem(delegate{
                string s=null;
                try{s=ReadText(seq);}catch(Exception){}
                try{ui.Post(delegate{
                    reading=false;
                    if(!Enabled)return;
                    if(captured==version && seq==last)Remember(s);
                    if(pending)ReadLatest();
                },null);}catch(InvalidOperationException){}
            });
        }
        static string ReadText(uint seq)
        {
            for(int i=0;!OpenClipboard(IntPtr.Zero);i++)
            {
                if(i>=4)return null;
                Thread.Sleep(20);
            }
            try
            {
                if(seq!=GetClipboardSequenceNumber() || !IsClipboardFormatAvailable(13))return null;
                // Skip protected and explicitly marked items, including password manager opt-outs.
                foreach(var name in new[]{"ExcludeClipboardContentFromMonitorProcessing",
                    "Clipboard Viewer Ignore","ClipboardHistoryIgnore",
                    "application/x-kde-passwordManagerHint","org.nspasteboard.ConcealedType"})
                    if(IsClipboardFormatAvailable(RegisterClipboardFormat(name)))return null;
                uint opt=RegisterClipboardFormat("CanIncludeInClipboardHistory");
                if(IsClipboardFormatAvailable(opt))
                {
                    var allowed=GetClipboardData(opt);
                    if(allowed==IntPtr.Zero || GlobalSize(allowed).ToUInt64()<4)return null;
                    var flag=GlobalLock(allowed);
                    if(flag==IntPtr.Zero)return null;
                    try{if(Marshal.ReadInt32(flag)!=1)return null;}
                    finally{GlobalUnlock(allowed);}
                }
                var data=GetClipboardData(13);
                if(data==IntPtr.Zero)return null;
                ulong n=GlobalSize(data).ToUInt64()/2;
                if(n<2 || n>MaxLength+1)return null;
                var p=GlobalLock(data);
                if(p==IntPtr.Zero)return null;
                try
                {
                    int count=0;
                    while(count<(int)n && Marshal.ReadInt16(p,2*count)!=0)count++;
                    return count==(int)n?null:Marshal.PtrToStringUni(p,count);
                }
                finally{GlobalUnlock(data);}
            }
            finally{CloseClipboard();}
        }
    }

    internal sealed partial class Flyout
    {
        void ClipsUpdated()
        {
            if(!closed && page==Item.Clips)
            {
                if(!features.Clips.Enabled && search!=null){search.Dispose();search=null;}
                if(features.Clips.Entries.Count==0 && search!=null)search.Clear();
                Build();
            }
        }
        void ClipboardPage()
        {
            Header("Clipboard","\uE77F");
            var clips=features.Clips;
            if(!clips.Enabled)
            {
                Note("Save the last 20 text copies in memory on this PC.");
                Note("Copied text can include passwords. History clears on lock, exit or when turned off.");
                Tile("Enable clipboard history","Enable",()=>{
                    if(!clips.Enable(true)){message="Unable to start clipboard history.";return;}
                    features.Config.RememberClips=true;features.Config.Save();message=null;
                    Build();if(search!=null)search.Focus();
                },null,true,"\uE77F");
                return;
            }
            if(search==null)
            {
                search=new TextBox {BorderStyle=BorderStyle.None,BackColor=Card,ForeColor=Ink,
                    Font=new Font("Segoe UI",15*scale,GraphicsUnit.Pixel),AccessibleName="Search copied text",
                    Bounds=new Rectangle(Px(29),Px(63),Px(298),Px(24))};
                search.TextChanged+=delegate{offset=0;message=null;Build();};
                search.KeyDown+=(o,e)=>{
                    if(e.KeyCode!=Keys.Enter)return;
                    e.SuppressKeyPress=true;
                    var match=clips.Entries.FirstOrDefault(s=>s.IndexOf(search.Text,StringComparison.CurrentCultureIgnoreCase)>=0);
                    if(match!=null)CopyEntry(match);
                };
                Controls.Add(search);
            }
            Choices(new[]{"Clear history","Turn off"},-1,i=>{
                if(i==0)clips.Clear();
                else
                {
                    search.Dispose();search=null;
                    features.Config.RememberClips=false;features.Config.Save();clips.Enable(false);
                }
                message=null;offset=0;
            },34);
            Caption("Search above   ·   Click a row to copy");
            var found=clips.Entries.Where(s=>s.IndexOf(search.Text,StringComparison.CurrentCultureIgnoreCase)>=0).ToArray();
            if(found.Length==0)Note(clips.Entries.Count==0?"New text copies will appear here.":"No matching text.");
            foreach(var entry in found)
            {
                string preview=entry.Substring(0,Math.Min(entry.Length,140)).Replace('\r',' ').Replace('\n',' ').Replace('\t',' ');
                Block(47,(g,r,h)=>{
                    Fill(g,r,9,h?Bright:Card);
                    Label(g,preview,new Rectangle(r.X+11,r.Top,r.Width-57,r.Height),13,Ink);
                    Symbol(g,"\uE711",new Rectangle(r.Right-40,r.Y,40,r.Height),13,Sub);
                },p=>{if(p.X>=Body-40)clips.Forget(entry);else CopyEntry(entry);});
                y+=5;
            }
            y=Math.Max(y,330);
        }
        void CopyEntry(string s)
        {
            try
            {
                Clipboard.SetText(s,TextDataFormat.UnicodeText);
                message="Copied. Paste with Ctrl + V.";
                if(!Pinned)Close();else Build();
            }
            catch(ExternalException){message="Clipboard busy. Try again.";Build();}
        }
    }
}
