using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace HardwareBar
{
    internal sealed class ShelfApp
    {
        internal enum Source { Pinned, Open, Frequent }
        internal readonly Source Origin;
        internal readonly AppWindow[] Windows;
        internal readonly bool Active, Minimized;
        internal readonly string Key;
        internal ShelfApp(Source source,string key,IEnumerable<AppWindow> windows)
        {
            Origin=source;Key=key;
            Windows=windows.OrderBy(w=>w.Handle.ToInt64()).ToArray();
            Active=Windows.Any(w=>w.Active);
            Minimized=Windows.Length>0 && Windows.All(w=>w.Minimized);
        }
        internal bool Same(ShelfApp other)
        {
            if(other==null || Active!=other.Active || Minimized!=other.Minimized ||
               Origin!=other.Origin || !AppShelf.Same(Key,other.Key) ||
               Windows.Length!=other.Windows.Length)return false;
            for(int i=0;i<Windows.Length;i++)if(!Windows[i].Same(other.Windows[i]))return false;
            return true;
        }
        internal bool Pinned {get{return Origin==Source.Pinned;}}
        internal string Detail
        {
            get{
                if(Windows.Length>1)return Windows.Length+" windows   ·   Click to choose";
                if(Windows.Length==1)return Active?"Active   ·   Click to minimize":Minimized?"Minimized   ·   Click to restore":"Click to switch";
                if(Origin==Source.Frequent)return "Most used this week   ·   Right-click to pin";
                return "Pinned";
            }
        }
    }

    // Owns only the temporary app buttons. Persistent pins keep their order,
    // icons and target in ShortcutStore, including the user's ungrouped tools.
    internal sealed class AppShelf : IDisposable
    {
        internal List<Shortcut> Items=new List<Shortcut>();
        static readonly StringComparer Compare=StringComparer.OrdinalIgnoreCase;
        internal static bool Same(string a,string b){return Compare.Equals(a,b);}
        internal static string ProgramOf(Shortcut pin)
        {
            if(!String.IsNullOrEmpty(pin.ProgramPath))return pin.ProgramPath;
            if(pin.IsTool || !pin.Target.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) ||
                pin.Target.Length<4 || pin.Target[1]!=':')return null;
            return pin.Target;
        }
        internal static int Section(Shortcut pin)
        {
            return pin.App==null?0:(int)pin.App.Origin;
        }
        internal static bool Temporary(Shortcut pin)
        {return pin!=null && pin.App!=null && !pin.App.Pinned;}

        internal bool Update(IList<Shortcut> pins,Settings cfg,IList<AppWindow> windows,
            string[] suggestions,IDictionary<string,string> programs)
        {
            var next=new List<Shortcut>();
            var groups=new Dictionary<string,List<AppWindow>>(Compare);
            var order=new List<string>();
            foreach(var w in windows)
            {
                List<AppWindow> group;
                if(!groups.TryGetValue(w.Identity,out group)){
                    groups.Add(w.Identity,group=new List<AppWindow>());
                    order.Add(w.Identity);
                }
                group.Add(w);
            }
            var taken=new HashSet<string>(Compare);
            var stems=new HashSet<string>(Compare);
            var old=new Dictionary<string,Shortcut>(Compare);
            foreach(var link in Items)if(Temporary(link))old[link.App.Key]=link;
            bool changed=false;
            foreach(var link in pins)
            {
                if(cfg.GroupTools && link.IsTool)continue;
                var key=ProgramOf(link);
                if(key!=null)
                {
                    if(!taken.Add(key))continue;
                    stems.Add(Path.GetFileNameWithoutExtension(key));
                    List<AppWindow> live;
                    groups.TryGetValue(key,out live);
                    var app=new ShelfApp(ShelfApp.Source.Pinned,key,live??new List<AppWindow>());
                    if(!app.Same(link.App)){link.App=app;changed=true;}
                }
                next.Add(link);
            }
            // Preserve running app positions across focus changes. Append newly
            // opened apps in opening order rather than reshuffling by z-order.
            foreach(string key in Items.Where(Temporary).Select(s=>s.App.Key).Concat(order.AsEnumerable().Reverse()))
            {
                List<AppWindow> live;
                if(!groups.TryGetValue(key,out live))continue;
                if(live[0].Program!=null)stems.Add(Path.GetFileNameWithoutExtension(live[0].Program));
                if(!cfg.RunningApps || !taken.Add(key))continue;
                changed |= Append(next,old,ShelfApp.Source.Open,key,live[0].Label,live[0].Program,live);
            }
            int count=0;
            foreach(string name in suggestions)
            {
                if(count>=cfg.Suggestions)break;
                string path;
                if(stems.Contains(name) || !AppWindows.CanSuggest(name) ||
                    !programs.TryGetValue(name,out path) || String.IsNullOrEmpty(path) ||
                    !taken.Add(path))continue;
                stems.Add(name);
                string label=Same(name,"explorer")?"File Explorer":QuickLink.SuggestName(path);
                if(label.Length>0)label=Char.ToUpperInvariant(label[0])+label.Substring(1);
                changed |= Append(next,old,ShelfApp.Source.Frequent,path,label,path,new AppWindow[0]);
                count++;
            }
            foreach(var entry in old.Values)if(!next.Contains(entry) && entry.Icon!=null)
            {
                entry.Icon.Dispose();entry.Icon=null;
            }
            if(!changed && Items.SequenceEqual(next))return false;
            Items=next;
            return true;
        }
        static bool Append(List<Shortcut> next,Dictionary<string,Shortcut> old,ShelfApp.Source source,
            string key,string name,string target,IEnumerable<AppWindow> windows)
        {
            Shortcut pin;
            if(!old.TryGetValue(key,out pin) || !Same(pin.Target,target??""))
                pin=new Shortcut(name,target??""){ProgramPath=target};
            next.Add(pin);
            var app=new ShelfApp(source,key,windows);
            if(app.Same(pin.App))return false;
            pin.App=app;return true;
        }
        public void Dispose()
        {
            foreach(var pin in Items)if(Temporary(pin) && pin.Icon!=null)pin.Icon.Dispose();
            Items.Clear();
        }
    }

    internal sealed partial class Controller
    {
        readonly AppShelf shelf=new AppShelf();
        internal List<Shortcut> Buttons {get{return shelf.Items;}}
        IList<AppWindow> windowList=new AppWindow[0];
        readonly Dictionary<string,string> knownPrograms=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        string[] recommended=new string[0];
        bool scanInProgress,catalogStarted,shelfLocked;
        int scanStarted,scanEpoch;
        IntPtr lastFocus;
        static void RememberProgram(IDictionary<string,string> programs,string path)
        {
            if(!ShortcutIcon.LocalProgram(path))return;
            string key=Path.GetFileNameWithoutExtension(path);
            if(!AppWindows.CanSuggest(key))return;
            string prior;
            // Ambiguous executable names should not suggest the wrong app.
            if(programs.TryGetValue(key,out prior) && !AppShelf.Same(path,prior))programs[key]=null;
            else programs[key]=path;
        }
        void LoadProgramCatalog()
        {
            if(catalogStarted || recommended.Length==0)return;
            catalogStarted=true;
            int epoch=scanEpoch;
            ThreadPool.QueueUserWorkItem(delegate{
                var list=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                try{
                    RememberProgram(list,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"));
                    foreach(var s in Flyout.Applications(true))
                    {
                        if(disposed || scanEpoch!=epoch)return;
                        string target=ShortcutIcon.ProgramFor(s.Target);
                        if(target!=null)RememberProgram(list,target);
                    }
                }catch(Exception){/* Keep the session fallback for an unavailable Start menu. */}
                try{dispatcher.BeginInvoke((Action)delegate{
                    if(disposed || scanEpoch!=epoch || recommended.Length==0)return;
                    foreach(var path in list.Values)if(path!=null)RememberProgram(knownPrograms,path);
                    RefreshShelf();
                });}catch(InvalidOperationException){}
            });
        }
        void ForgetSuggestions()
        {
            recommended=new string[0];
            scanEpoch++;catalogStarted=false;
            knownPrograms.Clear();
        }
        void PollShelf()
        {
            bool visible=!hidden && !shelfLocked && bars.Any(b=>b.Visible);
            bool wanted=visible && Config.Suggestions>0 && desktopLink!=null;
            var names=desktopLink==null?new string[0]:desktopLink.Suggest(wanted);
            if(!recommended.SequenceEqual(names))
            {
                if(names.Length==0)ForgetSuggestions();
                else recommended=names;
                RefreshShelf();
            }
            if(!visible || scanInProgress)return;
            LoadProgramCatalog();
            bool scan=Config.RunningApps || Pins.Any(p=>AppShelf.ProgramOf(p)!=null) || names.Length>0;
            if(!scan){if(windowList.Count!=0){windowList=new AppWindow[0];RefreshShelf();}return;}
            int now=Environment.TickCount;
            var fg=Host.GetForegroundWindow();
            if(fg==lastFocus && unchecked((uint)(now-scanStarted))<900)return;
            scanStarted=now;lastFocus=fg;scanInProgress=true;
            int generation=scanEpoch;
            ThreadPool.QueueUserWorkItem(delegate{
                List<AppWindow> list=null;
                try{list=AppWindows.Scan();}catch(Exception){}
                try{dispatcher.BeginInvoke((Action)delegate{
                    scanInProgress=false;
                    if(disposed || list==null || generation!=scanEpoch || shelfLocked)return;
                    windowList=list;
                    if(recommended.Length!=0)
                        foreach(var w in list)if(w.Program!=null)RememberProgram(knownPrograms,w.Program);
                    RefreshShelf();
                });}catch(InvalidOperationException){}
            });
        }
        void RefreshShelf(bool placement=false)
        {
            if(disposed)return;
            bool changed=shelf.Update(Pins,Config,windowList,recommended,knownPrograms);
            if(!changed && !placement)return;
            if(menu!=null && menu.Visible && placement)menu.Close();
            foreach(var bar in bars)if(!bar.IsDisposed)
            {
                if(placement)bar.Place();
                else bar.RefreshApps();
            }
            RequestIcons();
        }
        void LockShelf(bool locked)
        {
            shelfLocked=locked;scanStarted=0;
            if(locked){
                if(desktopLink!=null)desktopLink.Suggest(false);
                ForgetSuggestions();windowList=new AppWindow[0];RefreshShelf();
            }
        }
    }
}
