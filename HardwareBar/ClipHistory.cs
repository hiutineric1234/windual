using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace HardwareBar
{
    internal sealed class ClipEntry
    {
        internal uint Id;
        internal DateTime Time;
        internal readonly string Text;
        internal readonly ClipPicture Picture;
        internal readonly bool Sensitive;
        internal int Bytes {get{return Picture==null?Text.Length*2:Picture.Png.Length+Picture.Thumb.Length;}}
        internal ClipEntry(string text){Text=text;Sensitive=LooksPrivate(text);}
        internal ClipEntry(ClipPicture picture){Picture=picture;}
        internal bool Same(ClipEntry other)
        {
            if(Picture==null || other.Picture==null)return Picture==null && other.Picture==null && Text==other.Text;
            if(Picture.Width!=other.Picture.Width || Picture.Height!=other.Picture.Height)return false;
            byte[] a=Picture.Png,b=other.Picture.Png;
            if(a.Length!=b.Length)return false;
            for(int i=a.Length-1;i>=0;i--)if(a[i]!=b[i])return false;
            return true;
        }
        // Plain text has no reliable password flag. This is a conservative
        // display hint only. Explicitly protected clipboard data is rejected
        // entirely before retrieving any text or image bytes.
        internal static bool LooksPrivate(string text)
        {
            var v=text.Trim();
            if(v.Length==0)return false;
            string lower=v.ToLowerInvariant();
            foreach(string tag in new[]{"password","passcode","passphrase","one-time code","verification code",
                "recovery code","security code","api_key","apikey","api-key","access_token","token=",
                "secret=","authorization:","bearer ","private key","otp:","密碼","密码","驗證碼","验证码"})
                if(lower.Contains(tag))return true;
            foreach(string prefix in new[]{"ghp_","github_pat_","sk-","eyj","otpauth://","xoxb-","xoxp-"})
                if(lower.StartsWith(prefix,StringComparison.Ordinal))return true;
            int digits=0,letters=0,upper=0,lowercase=0,other=0,spaces=0;
            foreach(char c in v)
            {
                if(Char.IsDigit(c))digits++;
                else if(Char.IsLetter(c)){letters++;if(Char.IsUpper(c))upper++;if(Char.IsLower(c))lowercase++;}
                else if(Char.IsWhiteSpace(c))spaces++;
                else if(c>' ' && c<127)other++;
            }
            if(letters==0 && digits>=4 && digits<=19 && v.All(c=>Char.IsDigit(c)||Char.IsWhiteSpace(c)||c=='-'))return true;
            if(spaces!=0 || v.Length<6)return false;
            if((lower.StartsWith("https://",StringComparison.Ordinal)||lower.StartsWith("http://",StringComparison.Ordinal)) &&
                !v.Contains("@") && !v.Contains("?"))return false;
            if(v.Contains("\\") && v.Contains(":") && v.IndexOf(':')==1)return false;
            if(letters>0 && digits>0 && (other>0 || upper>0 || v.Length>=8))return true;
            if(upper>0 && lowercase>0 && (other>0 || v.Length>=14))return true;
            return v.Length>=10 && letters>0 && other>=2 && !v.Contains("/") && !v.Contains("@");
        }
        internal bool Masked(bool maskAll){return Picture==null && (Sensitive || maskAll);}
        internal string Preview(bool maskAll)
        {
            if(Picture!=null)return "";
            if(Masked(maskAll))return "*** ***";
            var result=new StringBuilder();
            foreach(char c in Text)
            {
                if(result.Length>=160)break;
                if(Char.IsWhiteSpace(c) || Char.IsControl(c))
                {
                    if(result.Length>0 && result[result.Length-1]!=' ')result.Append(' ');
                }
                else result.Append(c);
            }
            if(result.Length>0 && Char.IsHighSurrogate(result[result.Length-1]))result.Length--;
            return result.ToString().TrimEnd();
        }
        internal bool Matches(string query,bool maskAll)
        {
            if(String.IsNullOrWhiteSpace(query))return true;
            return Picture!=null?("Picture "+Picture.Width+" × "+Picture.Height).IndexOf(query,StringComparison.CurrentCultureIgnoreCase)>=0:
                !Masked(maskAll) && Text.IndexOf(query,StringComparison.CurrentCultureIgnoreCase)>=0;
        }
    }

    // New copies only. Never poll old contents, persist originals or send paste keys.
    internal sealed class ClipHistory : NativeWindow, IDisposable
    {
        const int WM_CLIPBOARDUPDATE=0x031D,MaxLength=16384;
        internal const int Limit=20,MaxBytes=48*1024*1024;
        readonly IClipPort port;
        readonly Func<DateTime> utc;
        internal ClipHistory(IClipPort source=null,Func<DateTime> clock=null)
        {
            port=source??new WindowsClipPort();
            utc=clock??(()=>DateTime.UtcNow);
        }
        public bool Enabled {get;private set;}
        internal bool Pictures {get;private set;}
        internal bool MaskAll {get;private set;}
        internal readonly List<ClipEntry> Entries=new List<ClipEntry>();
        public event Action Changed;
        uint last,nextId;
        volatile int version;
        int copyVersion;
        internal const int PauseLength=10*60;
        internal long PausedUntil {get;private set;}
        internal bool Paused {get{return PausedUntil!=0;}}
        internal int RemainingSeconds
        {
            get
            {
                if(!Paused)return 0;
                long remain=PausedUntil-utc().Ticks;
                return (int)Math.Max(1,Math.Min(PauseLength,(remain+TimeSpan.TicksPerSecond-1)/TimeSpan.TicksPerSecond));
            }
        }
        internal string PauseClock
        {
            get{int s=RemainingSeconds;return (s/60).ToString("00")+":"+(s%60).ToString("00");}
        }
        internal long NewDeadline {get{return utc().AddSeconds(PauseLength).Ticks;}}
        internal void SetPause(long until)
        {
            if(!Enabled)return;
            until=until>utc().Ticks?Math.Min(until,NewDeadline):0;
            if(until==PausedUntil)return;
            // Invalidate delayed reads, re-copies and notifications queued while
            // paused. In particular, do not import the last private copy on resume.
            version++;copyVersion++;pending=false;
            PausedUntil=until;
            last=port.Sequence;
            Notify();
        }
        internal bool ExpirePause()
        {
            if(!Paused || utc().Ticks<PausedUntil)return false;
            SetPause(0);return true;
        }
        bool pending,reading,suspended;
        SynchronizationContext ui;
        internal void Configure(bool pictures,bool maskAll)
        {
            if(pictures==Pictures && maskAll==MaskAll)return;
            if(Pictures!=pictures){
                version++;pending=false;copyVersion++;
                if(!pictures)Entries.RemoveAll(e=>e.Picture!=null);
            }
            Pictures=pictures;MaskAll=maskAll;Notify();
        }
        public bool Enable(bool on)
        {
            if(Enabled==on)return true;
            if(!on)
            {
                Enabled=false;PausedUntil=0;
                port.Stop(Handle);
                DestroyHandle();Clear();return true;
            }
            try
            {
                ui=SynchronizationContext.Current;
                if(ui==null)return false;
                CreateHandle(new CreateParams{Parent=new IntPtr(-3),Caption="Windual clipboard"});
                last=port.Sequence;
                Enabled=port.Listen(Handle);
                if(!Enabled)DestroyHandle();
            }
            catch(Exception){if(Handle!=IntPtr.Zero)DestroyHandle();Enabled=false;}
            Notify();
            return Enabled;
        }
        internal void Suspend(bool locked)
        {
            suspended=locked;
            if(Enabled)last=port.Sequence;
            if(locked)Clear();
        }
        public void Dispose(){Enable(false);Entries.Clear();}
        public void Clear()
        {
            version++;copyVersion++;pending=false;Entries.Clear();
            Notify();
        }
        void Notify(){if(Changed!=null)Changed();}
        internal void Remember(string s)
        {
            if(!String.IsNullOrWhiteSpace(s) && s.Length<=MaxLength)Remember(new ClipEntry(s));
        }
        internal void Remember(ClipEntry entry)
        {
            if(entry==null || suspended || Paused || (entry.Picture!=null && !Pictures) ||
                (entry.Picture==null && (String.IsNullOrWhiteSpace(entry.Text)||entry.Text.Length>MaxLength)))return;
            var prior=Entries.FirstOrDefault(e=>e==entry || e.Same(entry));
            if(prior!=null){Entries.Remove(prior);entry=prior;}
            else {if(++nextId==0)nextId++;entry.Id=nextId;}
            entry.Time=DateTime.Now;
            Entries.Insert(0,entry);
            while(Entries.Count>Limit || Entries.Sum(e=>e.Bytes)>MaxBytes)Entries.RemoveAt(Entries.Count-1);
            Notify();
        }
        internal void Forget(uint id)
        {
            if(Entries.RemoveAll(e=>e.Id==id)>0){copyVersion++;Notify();}
        }
        protected override void WndProc(ref Message m)
        {
            if(m.Msg==WM_CLIPBOARDUPDATE && Enabled && !suspended && !Paused)
            {
                uint seq=port.Sequence;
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
            bool pictures=Pictures;
            reading=true;pending=false;
            ThreadPool.QueueUserWorkItem(delegate{
                ClipEntry entry=null;
                try{entry=ReadEntry(seq,pictures,captured);}catch(Exception){}
                try{ui.Post(delegate{
                    reading=false;
                    if(!Enabled || suspended || Paused)return;
                    if(captured==version && seq==last && seq==port.Sequence)Remember(entry);
                    if(pending)ReadLatest();
                },null);}catch(InvalidOperationException){}
            });
        }
        internal static bool PrivateApp(string name)
        {
            return !String.IsNullOrEmpty(name) && new[]{"Bitwarden","BitwardenApp","KeePass","KeePassXC","1Password","1Password-BrowserSupport"}
                .Any(n=>name.Equals(n,StringComparison.OrdinalIgnoreCase) || name.StartsWith(n+".",StringComparison.OrdinalIgnoreCase));
        }
        bool Excluded()
        {
            foreach(var name in new[]{"ExcludeClipboardContentFromMonitorProcessing",
                "Clipboard Viewer Ignore","ClipboardHistoryIgnore",
                "application/x-kde-passwordManagerHint","org.nspasteboard.ConcealedType"})
                if(port.Offers(name))return true;
            if(PrivateApp(port.Owner))return true;
            foreach(var option in new[]{"CanIncludeInClipboardHistory","CanUploadToCloudClipboard"})
            {
                if(!port.Offers(option))continue;
                var flag=port.Read(option,64);
                if(flag==null || flag.Length<4 || BitConverter.ToInt32(flag,0)!=1)return true;
            }
            return false;
        }
        ClipEntry ReadEntry(uint seq,bool pictures,int captured)
        {
            string[] formats=pictures?new[]{"PNG","image/png","CF_DIBV5","CF_DIB","CF_UNICODETEXT"}:new[]{"CF_UNICODETEXT"};
            // Unlock the clipboard before decoding any pixels. If an advertised
            // format is invalid, try the next one only for this same sequence.
            int index=0;
            while(index<formats.Length)
            {
                for(int i=0;;i++)
                {
                    if(captured!=version)return null;
                    if(port.Open())break;
                    if(i>=5)return null;
                    Thread.Sleep(18);
                }
                byte[] raw=null;
                string name=null;
                try
                {
                    if(captured!=version || seq!=port.Sequence || Excluded() || port.Offers("CF_HDROP"))return null;
                    while(index<formats.Length && raw==null && captured==version)
                    {
                        name=formats[index++];
                        int max=name=="CF_UNICODETEXT"?(MaxLength+1)*2+16:
                            name=="PNG" || name=="image/png"?ClipPicture.MaxPng:ClipPicture.MaxDib;
                        raw=port.Read(name,max);
                    }
                }
                finally{port.Close();}
                if(raw==null)return null;
                if(name=="CF_UNICODETEXT")
                {
                    int end=0;
                    while(end+1<raw.Length && (raw[end]!=0 || raw[end+1]!=0))end+=2;
                    if(end+1>=raw.Length || end==0 || end>MaxLength*2)return null;
                    string text=Encoding.Unicode.GetString(raw,0,end);
                    return String.IsNullOrWhiteSpace(text)?null:new ClipEntry(text);
                }
                var image=name=="PNG" || name=="image/png"?ClipPicture.ReadPng(raw):ClipPicture.ReadDib(raw);
                if(image!=null)return new ClipEntry(image);
            }
            return null;
        }

        internal void Copy(uint id,Action<bool> done)
        {
            var item=Entries.FirstOrDefault(e=>e.Id==id);
            if(item==null || !Enabled || suspended || Paused){done(false);return;}
            int job=++copyVersion;
            uint start=port.Sequence;
            if(item.Picture==null){FinishCopy(item,null,start,job,done);return;}
            ThreadPool.QueueUserWorkItem(delegate{
                Bitmap bitmap=null;
                try{bitmap=item.Picture.Decode();}catch(Exception){}
                try{ui.Post(delegate{
                    using(bitmap)FinishCopy(item,bitmap,start,job,done);
                },null);}catch(InvalidOperationException){if(bitmap!=null)bitmap.Dispose();}
            });
        }
        void FinishCopy(ClipEntry item,Bitmap image,uint seq,int job,Action<bool> done)
        {
            if(!Enabled || suspended || Paused || job!=copyVersion || !Entries.Contains(item) ||
                seq!=port.Sequence || (item.Picture!=null && image==null)){done(false);return;}
            bool copied=false;
            try
            {
                if(item.Picture==null)
                {
                    var data=new DataObject();
                    data.SetText(item.Text,TextDataFormat.UnicodeText);
                    if(item.Masked(MaskAll))
                        data.SetData("ExcludeClipboardContentFromMonitorProcessing",false,
                            new System.IO.MemoryStream(new byte[]{1,0,0,0},false));
                    port.Write(data);
                }
                else port.Write(item.Picture.Formats(image));
                last=port.Sequence;
                copied=true;
            }
            catch(ExternalException){}
            catch(InvalidOperationException){}
            catch(ArgumentException){}
            catch(ThreadStateException){}
            if(copied && Enabled && !suspended && !Paused && job==copyVersion)Remember(item);
            done(copied);
        }
    }

    internal sealed partial class BarTools
    {
        internal void SetClipPrivacy(bool pause)
        {
            if(!Clips.Enabled)return;
            Clips.SetPause(pause?Clips.NewDeadline:0);
            Config.ClipPauseUntil=Clips.PausedUntil;
            Config.Save();
        }
        internal void SyncClipPrivacy()
        {
            Clips.SetPause(Config.ClipPauseUntil);
            Config.ClipPauseUntil=Clips.PausedUntil;
        }
        internal bool SetClips(bool enabled,bool pictures,bool maskAll)
        {
            if(enabled && !Clips.Enable(true))return false;
            if(!enabled)Clips.Enable(false);
            Clips.Configure(pictures,maskAll);
            Config.RememberClips=enabled;
            Config.ClipPauseUntil=Clips.PausedUntil;
            Config.ClipPictures=pictures;
            Config.MaskClips=maskAll;
            Config.Save();
            return true;
        }
    }

    internal sealed partial class Flyout
    {
        int confirmClip=-1;
        DateTime confirmClipUntil;
        bool ConfirmClip(int action)
        {
            if(action==confirmClip && DateTime.UtcNow<confirmClipUntil)
            {
                confirmClip=-1;return true;
            }
            confirmClip=action;confirmClipUntil=DateTime.UtcNow.AddSeconds(4);
            Build();return false;
        }
        void ExpireClipConfirmation()
        {
            if(confirmClip>=0 && DateTime.UtcNow>=confirmClipUntil){confirmClip=-1;Build();}
        }
        [DllImport("user32.dll",CharSet=CharSet.Unicode,EntryPoint="SendMessageW",ExactSpelling=true)]
        static extern IntPtr SearchCue(IntPtr hwnd,int msg,IntPtr show,string cue);
        void ClipsUpdated()
        {
            if(closed || page!=Item.Clips)return;
            confirmClip=-1;
            bool conceal=features.Clips.Paused || !features.Clips.Enabled;
            if(conceal || features.Clips.Entries.Count==0 || features.Clips.MaskAll)
            {
                down=null;moving=false;hover=null;offset=0;
                if(Capture)Capture=false;
                parts.Clear();
            }
            if(conceal && search!=null){search.Dispose();search=null;}
            if(search!=null && (features.Clips.Entries.Count==0 || features.Clips.MaskAll))search.Clear();
            message=null;
            Build();
            Invalidate();
        }
        void ClipboardPage()
        {
            Header("Clipboard","\uE77F");
            var clips=features.Clips;
            if(!clips.Enabled)
            {
                Note("Keep up to 20 new copies in memory until you lock Windows, turn off history or exit the bar.");
                Note("Copied passwords can appear here. Use Hide text to mask every text preview.");
                Choices(new[]{"Text + pictures","Text only"},-1,i=>{
                    if(!features.SetClips(true,i==0,clips.MaskAll))message="Unable to start clipboard history.";
                    else message=null;
                    Build();if(search!=null)search.Focus();
                });
                return;
            }
            if(clips.Paused)
            {
                Block(120,(g,r,h)=>{
                    Fill(g,r,13,Card);
                    Symbol(g,"\uE72E",new Rectangle(r.X+10,r.Y+16,38,34),19,Blue);
                    Label(g,"History paused",new Rectangle(r.X+48,r.Y+12,r.Width-143,40),16,Ink);
                    Label(g,clips.PauseClock,new Rectangle(r.Right-93,r.Y+11,78,40),21,Blue,StringAlignment.Far);
                    Label(g,"Earlier copies are hidden. Anything you",new Rectangle(r.X+16,r.Y+53,r.Width-27,24),14,Sub);
                    Label(g,"copy now stays out of Windual.",new Rectangle(r.X+16,r.Y+75,r.Width-27,24),14,Sub);
                    int width=Math.Max(1,(r.Width-32)*clips.RemainingSeconds/ClipHistory.PauseLength);
                    Fill(g,new Rectangle(r.X+16,r.Bottom-13,r.Width-32,3),1,Line);
                    Fill(g,new Rectangle(r.X+16,r.Bottom-13,width,3),1,Blue);
                });
                y+=9;
                Choices(new[]{"Resume now","Restart 10 min"},-1,i=>features.SetClipPrivacy(i==1),37);
                return;
            }
            if(search==null)
            {
                search=new TextBox {BorderStyle=BorderStyle.None,BackColor=Card,ForeColor=Ink,
                    Font=new Font("Segoe UI",15*scale,GraphicsUnit.Pixel),AccessibleName="Search clipboard previews",
                    Bounds=new Rectangle(Px(54),Px(63),Px(271),Px(24)),MaxLength=160};
                search.TextChanged+=delegate{
                    offset=0;message=null;confirmClip=-1;
                    bool secure=ClipEntry.LooksPrivate(search.Text);
                    if(search.UseSystemPasswordChar!=secure)search.UseSystemPasswordChar=secure;
                    Build();
                };
                search.KeyDown+=(o,e)=>{
                    if(e.KeyCode!=Keys.Enter)return;
                    e.SuppressKeyPress=true;
                    var match=clips.Entries.FirstOrDefault(s=>s.Matches(search.Text,clips.MaskAll));
                    if(match!=null)CopyEntry(match.Id);
                };
                Controls.Add(search);
            }
            search.ReadOnly=clips.MaskAll;
            SearchCue(search.Handle,0x1501,new IntPtr(1),clips.MaskAll?"Text previews hidden":"Search clipboard");
            Choices(new[]{confirmClip==0?"Clear pictures?":clips.Pictures?"Pictures on":"Pictures off",
                clips.MaskAll?"Show text":"Hide text",confirmClip==2?"Turn off?":"Turn off"},-1,i=>{
                if((i==2 || i==0 && clips.Pictures && clips.Entries.Any(row=>row.Picture!=null)) && !ConfirmClip(i))return;
                offset=0;message=null;confirmClip=-1;
                features.SetClips(i!=2,i==0?!clips.Pictures:clips.Pictures,i==1?!clips.MaskAll:clips.MaskAll);
            },34);
            var found=clips.Entries.Where(s=>s.Matches(search.Text,clips.MaskAll)).ToArray();
            Block(38,(g,r,h)=>{
                var pill=new Rectangle(r.X,r.Y+2,139,32);
                Fill(g,pill,9,h?Bright:Card);
                Symbol(g,"\uE769",new Rectangle(pill.X+5,pill.Y,27,pill.Height),14,Blue);
                Label(g,"Pause 10 min",new Rectangle(pill.X+34,pill.Y,104,pill.Height),14,Blue);
                Label(g,clips.Entries.Count+" / "+ClipHistory.Limit,new Rectangle(r.X+147,r.Y,65,r.Height),12,Sub,StringAlignment.Center);
                if(clips.Entries.Count>0)
                    Label(g,confirmClip==3?"Clear all?":"Clear history",new Rectangle(r.Right-105,r.Y,100,r.Height),13,h?Ink:Sub,StringAlignment.Far);
            },p=>{
                if(p.X<139){features.SetClipPrivacy(true);return;}
                if(clips.Entries.Count>0 && p.X>=Body-105 && ConfirmClip(3)){offset=0;clips.Clear();}
            });
            y+=6;
            if(found.Length==0)Note(clips.Entries.Count==0?
                (clips.Pictures?"Copy text or a picture to see it here.":"New text copies will appear here."):"No matching previews.");
            foreach(var entry in found)
            {
                var pic=entry.Picture;
                bool hidden=entry.Masked(clips.MaskAll);
                string preview=pic!=null?"Picture":entry.Preview(clips.MaskAll);
                string detail=(pic!=null?pic.Width+" × "+pic.Height:hidden?"Hidden text":"Text")+"   ·   "+entry.Time.ToString("HH:mm");
                Block(60,(g,r,h)=>{
                    Fill(g,r,10,h?Bright:Card);
                    var box=new Rectangle(r.X+8,r.Y+9,55,42);
                    if(pic!=null)pic.Paint(g,box);
                    else Symbol(g,hidden?"\uE72E":"\uE8D2",box,19,hidden?Sub:Blue);
                    Label(g,preview,new Rectangle(r.X+73,r.Top+7,r.Width-114,24),14,Ink);
                    Label(g,detail,new Rectangle(r.X+73,r.Top+30,r.Width-114,21),12,Sub);
                    Symbol(g,"\uE711",new Rectangle(r.Right-40,r.Y,40,r.Height),13,Sub);
                },p=>{if(p.X>=Body-40)clips.Forget(entry.Id);else CopyEntry(entry.Id);});
                y+=5;
            }
            y=Math.Max(y,330);
        }
        void CopyEntry(uint id)
        {
            features.Clips.Copy(id,ok=>{
                if(closed || page!=Item.Clips || !features.Clips.Enabled || features.Clips.Paused)return;
                if(ok && !Pinned){Close();return;}
                message=ok?"Copied. Paste with Ctrl + V.":"Couldn’t copy. Try again.";
                if(ok)offset=0;
                Build();
            });
        }
    }
}
