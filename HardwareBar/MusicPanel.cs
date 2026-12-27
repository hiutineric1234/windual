using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace HardwareBar
{
    internal sealed partial class Flyout
    {
        enum MusicView { NowPlaying, Sources, Queue }
        MusicView musicPage;
        MediaList library=new MediaList();
        readonly WindowsPlayer windowsPlayer=new WindowsPlayer();
        readonly Timer musicFrames=new Timer{Interval=55};
        bool readingMusic,fileDialog,musicCommand,readAgain;
        double scrubbing=-1;
        string mediaMessage;
        LocalDeck Deck {get{return features.Deck;}}
        bool UsingFiles {get{return features.LocalMode && Deck.Files.Count>0;}}
        Playing Track {get{return UsingFiles?Deck.Snapshot():library.Selected;}}

        void SetupMusic()
        {
            Deck.Changed+=MusicChanged;
            musicFrames.Tick+=delegate{
                if(closed || !Visible || page!=Item.Music || musicPage!=MusicView.NowPlaying)
                {musicFrames.Stop();return;}
                Invalidate(new Rectangle(Px(16),Px(top-offset),Px(Body),Px(218)));
            };
        }
        void CloseMusic()
        {
            Deck.Changed-=MusicChanged;
            musicFrames.Dispose();library.Dispose();
        }
        void MusicChanged()
        {
            if(!closed && page==Item.Music)Build();
        }
        async void ReadMusic()
        {
            if(closed || page!=Item.Music || fileDialog || musicPage==MusicView.Queue)return;
            if(UsingFiles && musicPage==MusicView.NowPlaying){Build();return;}
            if(readingMusic){readAgain=true;return;}
            string key=features.MediaKey,prior=library.ArtKey;
            bool needTrack=musicPage==MusicView.NowPlaying;
            readingMusic=true;
            MediaList result=null;
            try{result=await Task.Run(()=>windowsPlayer.Read(key,prior,needTrack));}
            catch(Exception){mediaMessage="Can’t read Windows playback. You can still open a file.";}
            readingMusic=false;
            if(closed || page!=Item.Music || result==null){if(result!=null)result.Dispose();return;}
            if(key==features.MediaKey)
            {
                if(result.ArtKey==library.ArtKey && result.Art==null)
                {result.Art=library.Art;library.Art=null;}
                library.Dispose();library=result;
            }
            else result.Dispose();
            if(readAgain){readAgain=false;ReadMusic();}
            Build();
        }
        void MusicDetails(MusicView view)
        {
            musicPage=view;mediaMessage=null;Navigate(Item.Music);
        }
        void SelectMedia(string key,bool local)
        {
            if(!local && Deck.Active)Deck.Send(Transport.Toggle,0);
            features.LocalMode=local;features.MediaKey=key;
            mediaMessage=null;Back();
        }
        void OpenFiles()
        {
            if(fileDialog)return;
            using(var dialog=new OpenFileDialog{Title="Choose audio files",RestoreDirectory=true,Multiselect=true,
                CheckFileExists=true,Filter="Audio files|*.mp3;*.m4a;*.wav;*.flac;*.wma;*.aac"})
            {
                fileDialog=true;
                try
                {
                    if(dialog.ShowDialog(this)!=DialogResult.OK || closed)return;
                    features.LocalMode=true;mediaMessage=null;
                    Deck.Load(dialog.FileNames);
                    if(musicPage!=MusicView.NowPlaying)Back();
                    else Build();
                }
                catch(Exception){mediaMessage="Unable to open these files.";}
                finally{fileDialog=false;}
            }
        }
        async void TransportCommand(Playing item,Transport action,double seconds=0)
        {
            if(closed || musicCommand || item==null)return;
            mediaMessage=null;
            if(UsingFiles){Deck.Send(action,seconds);Build();return;}
            musicCommand=true;
            try
            {
                bool ok=await Task.Run(()=>WindowsPlayer.Send(item,action,seconds));
                if(closed)return;
                if(!ok)mediaMessage="The player didn’t accept that control.";
                else await Task.Delay(110);
            }catch(Exception){mediaMessage="The selected player is unavailable.";}
            finally{musicCommand=false;}
            if(!closed){ReadMusic();Build();}
        }
        void MusicSources()
        {
            Header("Playback source","\uE8D6");
            Caption("Windows media");
            if(library.Apps.Count==0)Note(readingMusic?"Finding media apps…":"Start playback in an app to see it here.");
            foreach(var item in library.Apps)
            {
                bool chosen=!UsingFiles && item==library.Selected;
                Tile(item.Source,item.Active?"Playing":"Paused",()=>SelectMedia(item.Key,false),
                    null,chosen,chosen?"\uE73E":"\uE8D6");
            }
            Caption("On this PC");
            if(Deck.Files.Count>0)Tile("Local queue",Deck.Files.Count+" files",()=>SelectMedia("",true),
                null,UsingFiles,"\uE8F1");
            Tile("Open audio files","›",OpenFiles,null,false,"\uE8B7");
        }
        void QueuePage()
        {
            Header("Play queue","\uE8F1");
            Tile("Clear queue","",()=>{features.LocalMode=false;Deck.Clear();Back();},null,false,"\uE74D");
            for(int n=0;n<Deck.Files.Count;n++)
            {
                int pos=n;bool chosen=n==Deck.Index;
                Tile(System.IO.Path.GetFileName(Deck.Files[n]),chosen?(Deck.Active?"Playing":"Current"):"",
                    ()=>{Deck.Open(pos,true);Back();},null,chosen,chosen?"\uE768":"\uE8D6");
            }
        }
        void Record(Graphics g,Rectangle r,Bitmap art,bool playing)
        {
            var st=g.Save();
            using(var path=Strip.Round(r.X,r.Y,r.Width,r.Height,14))
            {
                g.SetClip(path,CombineMode.Intersect);
                if(art!=null)
                {
                    g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    g.DrawImage(art,r);
                }
                else
                {
                    using(var bg=new LinearGradientBrush(r,Theme.Mix(Blue,Strip.Base,.16f),
                        Theme.Mix(Blue,Color.FromArgb(144,74,168),.67f),55f))g.FillRectangle(bg,r);
                    int x=r.X+r.Width/2,y=r.Y+r.Height/2;
                    using(var disc=new SolidBrush(Theme.Shade(4)))g.FillEllipse(disc,x-36,y-36,72,72);
                    using(var pen=new Pen(Color.FromArgb(41,Color.White),1))
                        for(int radius=17;radius<=33;radius+=4)g.DrawEllipse(pen,x-radius,y-radius,2*radius,2*radius);
                    using(var label=new SolidBrush(Blue))g.FillEllipse(label,x-14,y-14,28,28);
                    double angle=playing && Theme.Animate?(Environment.TickCount%5400)/5400d*Math.PI*2:-.6;
                    using(var pen=new Pen(Color.FromArgb(135,Color.White),2))
                        g.DrawArc(pen,x-30,y-30,60,60,(float)(angle*180/Math.PI),47);
                    using(var ink=new SolidBrush(Strip.Base))g.FillEllipse(ink,x-3,y-3,6,6);
                }
            }
            g.Restore(st);
        }
        void PlayerButton(int x,int width,Transport action,string icon,string name,bool active,Playing track)
        {
            bool middle=action==Transport.Toggle;
            parts.Add(new Part{Rect=new Rectangle(x,y,width,68),Hint=name,
                Click=active?(Action<Point>)(p=>TransportCommand(track,action)):null,
                Draw=(g,r,h)=>{
                    int s=middle?58:44;
                    var circle=new Rectangle(r.X+(r.Width-s)/2,r.Y+(r.Height-s)/2,s,s);
                    var fill=middle?(active?Blue:Line):active && h?Bright:Card;
                    Fill(g,circle,s/2,h && active?Theme.Mix(fill,Ink,.18f):fill);
                    Symbol(g,icon,r,middle?23:18,!active?Theme.Mix(Sub,Card,.52f):middle?Strip.Base:Ink);
                }});
        }
        void MusicPanel()
        {
            if(musicPage!=MusicView.NowPlaying)musicFrames.Stop();
            if(musicPage==MusicView.Queue){QueuePage();return;}
            if(musicPage==MusicView.Sources){MusicSources();return;}
            Header("Music","\uE8D6");
            var t=Track;
            bool has=t!=null,live=has && t.Active;
            musicFrames.Enabled=live && Theme.Animate;
            string heading=!has?"Nothing playing":String.IsNullOrWhiteSpace(t.Title)?t.Source:t.Title;
            string artist=!has?"Open a file or play in an app":!String.IsNullOrWhiteSpace(t.Artist)?t.Artist:t.Source;
            string status=!has?"READY":live?"PLAYING":UsingFiles && !Deck.Ready?"LOCAL FILE":"PAUSED";
            Block(172,(g,r,h)=>{
                using(var bg=new LinearGradientBrush(r,Theme.Mix(Card,Blue,.12f),Card,48f))
                using(var path=Strip.Round(r.X,r.Y,r.Width,r.Height,16))g.FillPath(bg,path);
                Record(g,new Rectangle(r.X+13,r.Y+13,90,90),UsingFiles?null:library.Art,live);
                for(int i=0;i<4;i++)
                {
                    int size=live && Theme.Animate?5+(int)(4*(1+Math.Sin(Environment.TickCount/146d+2*i))):new[]{4,9,12,6}[i];
                    Fill(g,new Rectangle(r.X+118+i*4,r.Y+29-size/2,2,size),1,live?Mint:Blue);
                }
                Label(g,status,new Rectangle(r.X+140,r.Y+17,168,23),11,live?Mint:Blue);
                Label(g,heading,new Rectangle(r.X+115,r.Y+39,199,33),18,Ink);
                Label(g,artist,new Rectangle(r.X+115,r.Y+72,199,23),13,Sub);
                int x=r.X+16,w=r.Width-32;
                double duration=has?t.Duration:0,pos=scrubbing>=0?scrubbing:has?t.At:0;
                int length=duration>0?(int)(w*Math.Min(1,pos/duration)):0;
                Fill(g,new Rectangle(x,r.Y+124,w,4),2,Line);
                if(length>0)Fill(g,new Rectangle(x,r.Y+124,length,4),2,Blue);
                if(has && t.CanSeek && duration>0)Fill(g,new Rectangle(x+length-5,r.Y+121,10,10),5,Ink);
                Label(g,duration>0?Playing.Stamp(pos):"–:––",new Rectangle(x,r.Y+135,100,24),12,Sub);
                Label(g,duration>0?Playing.Stamp(duration):"–:––",new Rectangle(r.Right-118,r.Y+135,102,24),12,Sub,StringAlignment.Far);
            });
            var card=parts.Last();
            card.Hint=heading+"\n"+artist;
            if(has && t.CanSeek && t.Duration>0)
            {
                card.DragTop=111;card.DragBottom=144;
                card.Drag=(x,release)=>{
                    scrubbing=t.Duration*Playing.Limit((x-16)/(double)(Body-32),1);
                    if(release){double pos=scrubbing;scrubbing=-1;TransportCommand(t,Transport.Seek,pos);}
                    Invalidate();
                };
            }
            y+=10;
            PlayerButton(54,64,Transport.Previous,"\uE892","Previous",has && t.CanPrevious,t);
            PlayerButton(143,70,Transport.Toggle,live?"\uE769":"\uE768",live?"Pause":"Play",has && t.CanPause,t);
            PlayerButton(238,64,Transport.Next,"\uE893","Next",has && t.CanNext,t);
            y+=81;
            if(!String.IsNullOrEmpty(mediaMessage))Note(mediaMessage);
            if(UsingFiles && !String.IsNullOrEmpty(Deck.Failure))Note(Deck.Failure);
            Tile("Playback source","›",()=>MusicDetails(MusicView.Sources),
                !has?"Select an app":t.Source,false,"\uE8AB");
            if(UsingFiles)
            {
                Slider("Player volume",Deck.Level,v=>Deck.Volume(v));
                Tile("Play queue",Deck.Files.Count+"   ›",()=>MusicDetails(MusicView.Queue),null,false,"\uE8F1");
            }
            Tile("Open audio files","›",OpenFiles,null,false,"\uE8B7");
        }
    }
}
