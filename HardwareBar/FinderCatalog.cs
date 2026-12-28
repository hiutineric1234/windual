using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace HardwareBar
{
    // A search term and a history entry are labels only. Opening always uses
    // a separate, already enumerated shortcut, package or live window.
    internal sealed class FoundApp
    {
        internal readonly string Title,Target,Program,Package,Stem,Key,Name,Alias,Initials,Keywords;
        internal readonly bool Pinned;
        internal AppWindow Window;
        internal FoundApp(string title,string target,string program=null,bool pinned=false,
                          string package=null,AppWindow window=null)
        {
            Title=title;Target=target;Program=program;Package=package;Pinned=pinned;Window=window;
            Stem=program!=null?Path.GetFileNameWithoutExtension(program):FinderCatalog.PackageStem(package);
            Name=FinderCatalog.Fold(title);
            Initials=new string(Name.Split(' ').Where(w=>w.Length>0).Select(w=>w[0]).ToArray());
            Alias=FinderCatalog.Fold(Stem);
            Keywords=FinderCatalog.SearchTerms(Stem);
            Key=package!=null?"pkg:"+package:program!=null?"app:"+program:
                target!=null?"link:"+target:window==null?"name:"+Name:"window:"+window.Identity;
        }
        internal bool Running {get{return Window!=null;}}
        internal string Detail {
            get {
                if(Running)return Window.Minimized?"Restore":"Switch";
                if(Pinned && QuickLink.IsScript(Target))return "Script";
                if(Pinned && Target!=null && (Target.StartsWith("https://",StringComparison.OrdinalIgnoreCase)
                    || Target.StartsWith("http://",StringComparison.OrdinalIgnoreCase)))return "Website";
                if(!Pinned && Target!=null && Target.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase))
                    return Target.IndexOf(@"\Desktop\",StringComparison.OrdinalIgnoreCase)>=0?"Desktop":"Start menu";
                return Pinned?"Pinned":Package!=null?"Windows app":"Application";
            }
        }
        internal bool Open()
        {
            if(Window!=null && AppWindows.Current(Window))return AppWindows.Switch(Window,false);
            if(Package!=null)
            {
                if(!ShellApps.ValidId(Package))return false;
                using(Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(
                    Environment.SpecialFolder.Windows),"explorer.exe"),@"shell:AppsFolder\"+Package){UseShellExecute=false})){}
                return true;
            }
            if(String.IsNullOrEmpty(Target))return false;
            using(Process.Start(QuickLink.Launch(QuickLink.Normalize(Target)))){}
            return true;
        }
    }

    internal sealed class FinderCatalog
    {
        static readonly StringComparer Match=StringComparer.OrdinalIgnoreCase;
        internal readonly List<FoundApp> Items=new List<FoundApp>();
        readonly Dictionary<string,FoundApp> keys=new Dictionary<string,FoundApp>(Match);
        readonly Dictionary<string,FoundApp> stems=new Dictionary<string,FoundApp>(Match);
        readonly Dictionary<string,FoundApp> labels=new Dictionary<string,FoundApp>(Match);

        // The display language of Windows need not match the user's IME.
        // Alternate names affect search only, never quick-open resolution.
        internal static string SearchTerms(string stem)
        {
            switch(stem.ToLowerInvariant())
            {
                case "notepad":return "notepad 記事本 记事本";
                case "calculatorapp":case "calc":return "calculator calc 小算盤 小算盘 計算機 计算器 計算器";
                case "explorer":return "file explorer 檔案總管 资源管理器 文件管理器";
                case "windowsterminal":case "wt":return "terminal wt 終端機 終端 终端";
                case "mspaint":return "paint 小畫家 畫圖 画图";
                case "snippingtool":return "snipping tool 剪取工具 截圖 截图";
                case "systemsettings":case "immersivecontrolpanel":return "settings 設定 設置 设置";
                case "photos":return "photos 相片 照片";
                case "taskmgr":return "task manager 工作管理員 任务管理器";
                case "code":return "vs code vscode visual studio code";
                case "chrome":return "google chrome 谷歌瀏覽器 谷歌浏览器";
                case "msedge":return "microsoft edge 瀏覽器 浏览器";
                case "whatsapp.root":return "whatsapp whats app";
                default:return "";
            }
        }

        internal static string PackageStem(string id)
        {
            if(String.IsNullOrEmpty(id))return "";
            var name=id.Split('_')[0].Split('.').Last();
            switch(name.ToLowerInvariant())
            {
                case "windowsnotepad":return "notepad";
                case "whatsappdesktop":case "whatsapp":return "whatsapp.root";
                case "windowscalculator":return "calculatorapp";
                case "windowsphotos":case "photos":return "photos";
                case "zunemusic":return "microsoft.media.player";
                case "windowsterminal":return "windowsterminal";
                case "paint":return "mspaint";
                case "screensketch":return "snippingtool";
                case "windowsstore":return "winstore.app";
                default:return name;
            }
        }
        internal static string Fold(string value)
        {
            if(String.IsNullOrWhiteSpace(value))return "";
            try{value=value.Normalize(NormalizationForm.FormKD);}
            catch(ArgumentException){/* A partial UTF-16 keystroke is allowed. */}
            var b=new StringBuilder(value.Length);
            bool gap=false;
            foreach(char c in value)
            {
                if(CharUnicodeInfo.GetUnicodeCategory(c)==UnicodeCategory.NonSpacingMark)continue;
                if(!Char.IsLetterOrDigit(c) && !Char.IsSurrogate(c)){gap=b.Length>0;continue;}
                if(gap)b.Append(' ');
                b.Append(Char.ToLowerInvariant(c));gap=false;
            }
            return b.ToString();
        }
        static void AddUnique(Dictionary<string,FoundApp> list,string key,FoundApp item)
        {
            if(String.IsNullOrEmpty(key))return;
            FoundApp existing;
            if(list.TryGetValue(key,out existing) && existing!=item)list[key]=null;
            else list[key]=item;
        }
        void Add(FoundApp item)
        {
            if(item.Name.Length==0 || keys.ContainsKey(item.Key))return;
            keys.Add(item.Key,item);Items.Add(item);
            AddUnique(stems,item.Stem,item);
            if(!item.Pinned && (item.Package!=null || (item.Target!=null &&
                item.Target.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase))))AddUnique(labels,item.Name,item);
        }
        // Snapshots are cheap. Never mutate the cached Start menu entries
        // when attaching this particular desktop's current window handles.
        internal FinderCatalog(IEnumerable<Shortcut> pins,IEnumerable<FoundApp> installed,
                               IEnumerable<AppWindow> windows,IDictionary<string,string> known,string[] recent)
        {
            var live=new Dictionary<string,AppWindow>(Match);
            foreach(var w in windows)if(w.Program!=null && (!live.ContainsKey(w.Program) || w.Active))live[w.Program]=w;
            foreach(var p in pins)
            {
                if(p.IsTool || AppShelf.Temporary(p))continue;
                var program=AppShelf.ProgramOf(p);
                AppWindow window=null;
                if(program!=null)live.TryGetValue(program,out window);
                Add(new FoundApp(p.Label,p.Target,program,true,null,window));
            }
            foreach(var app in installed)
            {
                AppWindow window;
                if(app.Program!=null && live.TryGetValue(app.Program,out window))
                    Add(new FoundApp(app.Title,app.Target,app.Program,false,null,window));
                else Add(app);
            }
            foreach(var w in windows)
            {
                if(w.Program==null || keys.ContainsKey("app:"+w.Program))continue;
                var stem=Path.GetFileNameWithoutExtension(w.Program);
                FoundApp package;
                if(stems.TryGetValue(stem,out package) && package!=null && package.Package!=null)
                {
                    var merged=new FoundApp(package.Title,null,null,false,package.Package,w);
                    if(!package.Running || w.Active)
                    {
                        Items[Items.IndexOf(package)]=merged;
                        keys[package.Key]=stems[stem]=merged;
                        FoundApp label;
                        if(labels.TryGetValue(package.Name,out label) && label==package)labels[package.Name]=merged;
                    }
                    continue;
                }
                Add(new FoundApp(w.Label,w.Program,w.Program,false,null,live[w.Program]));
            }
            foreach(string name in recent)
            {
                string path;
                if(stems.ContainsKey(name) || !AppWindows.CanSuggest(name) ||
                   !known.TryGetValue(name,out path) || String.IsNullOrEmpty(path) ||
                   !Match.Equals(Path.GetFileNameWithoutExtension(path),name))continue;
                Add(new FoundApp(name,path,path));
            }
        }
        internal FoundApp Frequent(string name)
        {
            if(!AppWindows.CanSuggest(name))return null;
            FoundApp item;
            // Duplicate executable names are ambiguous even if one shortcut
            // happens to have the same title. Let the user choose instead.
            if(stems.TryGetValue(name,out item))return item;
            return labels.TryGetValue(Fold(name),out item)?item:null;
        }
        internal List<FoundApp> Top(string[] order,int limit)
        {
            var result=new List<FoundApp>();
            foreach(string n in order)
            {
                var app=Frequent(n);
                if(app!=null && !result.Contains(app))result.Add(app);
                if(result.Count>=limit)break;
            }
            return result;
        }
        static int Score(FoundApp app,string q,string[] tokens)
        {
            if(app.Name==q || app.Alias==q)return 0;
            if(app.Name.StartsWith(q,StringComparison.Ordinal) ||
                (q.Length>1 && app.Keywords.Length!=0 && (" "+app.Keywords+" ").Contains(" "+q+" ")))return 1;
            if(q.Length>1 && app.Initials==q)return 2;
            if(app.Alias.StartsWith(q,StringComparison.Ordinal) || app.Name.Contains(" "+q))return 3;
            if(app.Name.Contains(q) || app.Alias.Contains(q))return 4;
            if(app.Keywords.Contains(q))return 5;
            if(tokens.Length>1 && tokens.All(t=>app.Name.Contains(t) || app.Alias.Contains(t) || app.Keywords.Contains(t)))return 5;
            if(q.Length>=2 && app.Initials.StartsWith(q,StringComparison.Ordinal))return 6;
            return -1;
        }
        internal List<FoundApp> Results(string text,string[] order)
        {
            string q=Fold(text);
            if(q.Length==0)return new List<FoundApp>();
            var tokens=q.Split(' ');
            var frequent=Top(order,16);
            return Items.Select(a=>new {App=a,Score=Score(a,q,tokens),Rank=frequent.IndexOf(a)})
                .Where(a=>a.Score>=0)
                .OrderBy(a=>a.Score).ThenBy(a=>a.Rank<0?100:a.Rank)
                .ThenByDescending(a=>a.App.Pinned).ThenByDescending(a=>a.App.Running)
                .ThenBy(a=>a.App.Title,StringComparer.CurrentCultureIgnoreCase)
                .Select(a=>a.App).ToList();
        }
        // Only recurse within the two local Start menus. A desktop may
        // contain links too, but never scan its subfolders or network shares.
        static IEnumerable<Shortcut> LocalShortcuts()
        {
            var entries=new List<Shortcut>();
            var seen=new HashSet<string>(Match);
            foreach(var folder in new[]{Environment.SpecialFolder.Programs,Environment.SpecialFolder.CommonPrograms,
                Environment.SpecialFolder.DesktopDirectory,Environment.SpecialFolder.CommonDesktopDirectory})
            {
                bool recurse=folder==Environment.SpecialFolder.Programs || folder==Environment.SpecialFolder.CommonPrograms;
                var path=Environment.GetFolderPath(folder);
                if(path.Length<3 || path[1]!=':' || new DriveInfo(path.Substring(0,3)).DriveType!=DriveType.Fixed)continue;
                var pending=new Queue<string>();
                pending.Enqueue(path);
                while(pending.Count!=0)
                {
                    string dir=pending.Dequeue();
                    if(!seen.Add(dir))continue;
                    try
                    {
                        foreach(var file in Directory.EnumerateFiles(dir,"*.lnk"))
                            if(Match.Equals(Path.GetExtension(file),".lnk"))
                                entries.Add(new Shortcut(Path.GetFileNameWithoutExtension(file),file));
                        if(recurse)foreach(var child in Directory.EnumerateDirectories(dir))
                            if((File.GetAttributes(child)&FileAttributes.ReparsePoint)==0)pending.Enqueue(child);
                    }
                    catch(IOException){}catch(UnauthorizedAccessException){}
                }
            }
            return entries.OrderBy(s=>s.Label,StringComparer.CurrentCultureIgnoreCase);
        }
        internal static FoundApp[] Read()
        {
            var entries=new List<FoundApp>();
            foreach(var link in LocalShortcuts())
            {
                if(link.Label.StartsWith("Uninstall",StringComparison.OrdinalIgnoreCase) ||
                   link.Label.Contains("解除安裝"))continue;
                entries.Add(new FoundApp(link.Label,link.Target,ShortcutIcon.ProgramFor(link.Target)));
            }
            string explorer=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
            if(File.Exists(explorer))entries.Add(new FoundApp("File Explorer",explorer,explorer));
            ShellApps.AddPackages(entries);
            return entries.ToArray();
        }
    }
}
