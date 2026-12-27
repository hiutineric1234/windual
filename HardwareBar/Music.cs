using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Media.Control;
using Windows.Storage.Streams;
using MediaSession=Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using FilePlayer=System.Windows.Media.MediaPlayer;

namespace HardwareBar
{
    internal enum Transport { Previous, Toggle, Next, Seek }
    internal sealed class Playing
    {
        public string Title="",Artist="",Source="",Key="";
        public bool Active,CanPause,CanNext,CanPrevious,CanSeek;
        public double Position,Duration,Start;
        public MediaSession Session;
        public DateTime ReadAt=DateTime.UtcNow;
        public double At
        {
            get
            {
                double elapsed=Active?(DateTime.UtcNow-ReadAt).TotalSeconds:0;
                return Math.Max(0,Math.Min(Duration,Position+elapsed));
            }
        }
        public static string Stamp(double seconds)
        {
            if(!(seconds>=0) || seconds>Int32.MaxValue)return "–:––";
            var s=(int)seconds;
            return (s>=3600?(s/3600)+":"+(s%3600/60).ToString("00"):(s/60).ToString())+":"+(s%60).ToString("00");
        }
        public static double Limit(double n,double max){return n>=0 && n<=max?n:n>max?max:0;}
    }

    // Consult only local Windows transport sessions while the music panel is open.
    internal sealed class MediaList : IDisposable
    {
        public readonly List<Playing> Apps=new List<Playing>();
        public Playing Selected;
        public string ArtKey="";
        public Bitmap Art;
        public void Dispose(){if(Art!=null){Art.Dispose();Art=null;}}
    }

    internal sealed class WindowsPlayer
    {
        GlobalSystemMediaTransportControlsSessionManager manager;
        static async Task<T> Fetch<T>(IAsyncOperation<T> op)
        {
            var result=new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            op.Completed=(source,status)=>{
                try {result.TrySetResult(source.GetResults());}catch(Exception ex){result.TrySetException(ex);}
            };
            var task=result.Task;
            if(await Task.WhenAny(task,Task.Delay(3200)).ConfigureAwait(false)!=task)
            {
                try{op.Cancel();}catch(Exception){}
                throw new TimeoutException();
            }
            return await task.ConfigureAwait(false);
        }
        static string ShortApp(string id)
        {
            if(String.IsNullOrEmpty(id))return "Windows";
            if(id.IndexOf("spotify",StringComparison.OrdinalIgnoreCase)>=0)return "Spotify";
            if(id.IndexOf("zunemusic",StringComparison.OrdinalIgnoreCase)>=0)return "Media Player";
            string name=id.Split('!')[0].Split('_')[0];
            if(name.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))name=name.Substring(0,name.Length-4);
            name=name.Split('.').Last();
            return name.Length>0?Char.ToUpperInvariant(name[0])+name.Substring(1):"Windows";
        }
        static async Task<Bitmap> ImageOf(IRandomAccessStreamReference source)
        {
            if(source==null)return null;
            try
            {
                using(var stream=await Fetch(source.OpenReadAsync()).ConfigureAwait(false))
                {
                    if(stream.Size==0 || stream.Size>5*1024*1024)return null;
                    using(var reader=new DataReader(stream.GetInputStreamAt(0)))
                    {
                        uint n=await Fetch<uint>(reader.LoadAsync((uint)stream.Size)).ConfigureAwait(false);
                        if(n==0)return null;
                        var bytes=new byte[n];reader.ReadBytes(bytes);
                        using(var input=new MemoryStream(bytes))
                        using(var img=Image.FromStream(input,true,true))
                        {
                            if(img.Width>5000 || img.Height>5000)return null;
                            var small=new Bitmap(224,224);
                            using(var g=Graphics.FromImage(small))
                            {
                                g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                                int size=Math.Min(img.Width,img.Height);
                                g.DrawImage(img,new Rectangle(0,0,224,224),new Rectangle((img.Width-size)/2,(img.Height-size)/2,size,size),GraphicsUnit.Pixel);
                            }
                            return small;
                        }
                    }
                }
            }catch(Exception){return null;}
        }
        public async Task<MediaList> Read(string key,string lastArt,bool needArt)
        {
            var list=new MediaList();
            try
            {
                if(manager==null)manager=await Fetch(GlobalSystemMediaTransportControlsSessionManager.RequestAsync()).ConfigureAwait(false);
                var current=manager.GetCurrentSession();
                var names=new Dictionary<string,int>();
                foreach(var session in manager.GetSessions())
                {
                    try
                    {
                        string id=session.SourceAppUserModelId??"Windows";
                        int n;names.TryGetValue(id,out n);names[id]=n+1;
                        var p=new Playing{Source=ShortApp(id)+(n==0?"":" "+(n+1)),Key=id+"\n"+n,Session=session};
                        var info=session.GetPlaybackInfo();
                        if(info==null)continue;
                        var c=info.Controls;
                        p.Active=info.PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                        p.CanPause=c.IsPlayPauseToggleEnabled || (p.Active?c.IsPauseEnabled:c.IsPlayEnabled);
                        p.CanNext=c.IsNextEnabled;p.CanPrevious=c.IsPreviousEnabled;
                        p.CanSeek=c.IsPlaybackPositionEnabled;
                        list.Apps.Add(p);
                        if(p.Key==key || (session==current && String.IsNullOrEmpty(key)))list.Selected=p;
                    }catch(Exception){}
                }
                var chosen=list.Selected??list.Apps.FirstOrDefault(s=>s.Active)??list.Apps.FirstOrDefault();
                list.Selected=chosen;
                if(chosen==null || !needArt)return list;
                var props=await Fetch(chosen.Session.TryGetMediaPropertiesAsync()).ConfigureAwait(false);
                if(props!=null)
                {
                    chosen.Title=props.Title??"";
                    chosen.Artist=String.IsNullOrWhiteSpace(props.Artist)?props.AlbumTitle:props.Artist;
                    list.ArtKey=chosen.Key+"\n"+chosen.Title+"\n"+chosen.Artist;
                    if(list.ArtKey!=lastArt)list.Art=await ImageOf(props.Thumbnail).ConfigureAwait(false);
                }
                var tl=chosen.Session.GetTimelineProperties();
                if(tl!=null)
                {
                    chosen.Start=tl.StartTime.TotalSeconds;
                    double length=(tl.EndTime-tl.StartTime).TotalSeconds;
                    if(length>0 && length<TimeSpan.FromDays(30).TotalSeconds)chosen.Duration=length;
                    double elapsed=(DateTimeOffset.UtcNow-tl.LastUpdatedTime).TotalSeconds;
                    chosen.Position=Playing.Limit((tl.Position-tl.StartTime).TotalSeconds+
                        (chosen.Active && elapsed>0 && elapsed<3600?elapsed:0),chosen.Duration);
                    chosen.ReadAt=DateTime.UtcNow;
                }
            }
            catch(Exception){manager=null;}
            return list;
        }
        public static async Task<bool> Send(Playing item,Transport action,double seconds)
        {
            if(item==null || item.Session==null)return false;
            var session=item.Session;
            try
            {
                var info=session.GetPlaybackInfo();
                var c=info.Controls;
                if(action==Transport.Previous && c.IsPreviousEnabled)return await Fetch(session.TrySkipPreviousAsync());
                if(action==Transport.Next && c.IsNextEnabled)return await Fetch(session.TrySkipNextAsync());
                if(action==Transport.Toggle)
                {
                    if(c.IsPlayPauseToggleEnabled)return await Fetch(session.TryTogglePlayPauseAsync());
                    bool playing=info.PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                    if(playing && c.IsPauseEnabled)return await Fetch(session.TryPauseAsync());
                    if(!playing && c.IsPlayEnabled)return await Fetch(session.TryPlayAsync());
                }
                if(action==Transport.Seek && c.IsPlaybackPositionEnabled && item.Duration>0)
                    return await Fetch(session.TryChangePlaybackPositionAsync(TimeSpan.FromSeconds(
                        item.Start+Playing.Limit(seconds,item.Duration)).Ticks));
            }catch(Exception){}
            return false;
        }
    }

    // A queue chosen in the file dialog stays in memory until cleared or the app exits.
    internal sealed class LocalDeck : IDisposable
    {
        internal readonly List<string> Files=new List<string>();
        internal int Index=-1,Level=65;
        internal bool Active,Ready;
        internal string Failure;
        internal event Action Changed;
        FilePlayer voice;
        bool atEnd;
        internal void Notify(){if(Changed!=null)Changed();}
        public void Load(IEnumerable<string> files)
        {
            Clear();
            Files.AddRange(files.Where(f=>!String.IsNullOrEmpty(f)).Distinct(StringComparer.OrdinalIgnoreCase));
            if(Files.Count>0)Open(0,false);
        }
        public void Open(int index,bool start)
        {
            if(index<0 || index>=Files.Count)return;
            CloseFile();
            Index=index;Failure=null;atEnd=false;
            try
            {
                var entry=new FilePlayer{Volume=Level/100d};
                voice=entry;
                entry.MediaOpened+=(s,e)=>{
                    if(voice!=entry)return;
                    Ready=true;if(start){entry.Play();Active=true;}Notify();
                };
                entry.MediaFailed+=(s,e)=>{if(voice==entry)Failed();};
                entry.MediaEnded+=(s,e)=>{
                    if(voice!=entry)return;
                    if(index+1<Files.Count){Open(index+1,true);return;}
                    Active=false;atEnd=true;Notify();
                };
                entry.Open(new Uri(Path.GetFullPath(Files[index]),UriKind.Absolute));
                Notify();
            }catch(Exception){Failed();}
        }
        void Failed(){CloseFile();Failure="Can’t play this file. Try another audio format.";Notify();}
        void CloseFile()
        {
            var old=voice;voice=null;Active=Ready=false;
            if(old!=null)try{old.Close();}catch(Exception){}
        }
        public void Clear(){CloseFile();Files.Clear();Index=-1;Failure=null;Notify();}
        public void Volume(int value)
        {
            Level=Math.Max(0,Math.Min(100,value));if(voice!=null)voice.Volume=Level/100d;
        }
        public Playing Snapshot()
        {
            if(Index<0 || Index>=Files.Count)return null;
            var result=new Playing {Title=Path.GetFileNameWithoutExtension(Files[Index]),Source="Local files",
                Artist="Track "+(Index+1)+" of "+Files.Count,Active=Active,CanPause=Ready,
                CanPrevious=Index>0 || Ready,CanNext=Index+1<Files.Count};
            if(Ready && voice!=null && voice.NaturalDuration.HasTimeSpan)
            {
                result.Duration=voice.NaturalDuration.TimeSpan.TotalSeconds;
                result.Position=atEnd?result.Duration:voice.Position.TotalSeconds;
                result.CanSeek=result.Duration>0;
            }
            return result;
        }
        public void Send(Transport action,double seconds)
        {
            try
            {
                if(action==Transport.Next){Open(Index+1,Active);return;}
                if(action==Transport.Previous && Index>0){Open(Index-1,Active);return;}
                if(voice==null || !Ready)return;
                if(action==Transport.Toggle)
                {
                    if(Active)voice.Pause();
                    else {if(atEnd)voice.Position=TimeSpan.Zero;voice.Play();}
                    atEnd=false;Active=!Active;
                }
                else if(action==Transport.Seek || action==Transport.Previous)
                {
                    voice.Position=TimeSpan.FromSeconds(action==Transport.Previous?0:Playing.Limit(seconds,Snapshot().Duration));
                    atEnd=false;
                }
                Notify();
            }catch(Exception){Failed();}
        }
        public void Dispose(){CloseFile();Files.Clear();}
    }
}
