using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace HardwareBar
{
    internal sealed class Shortcut
    {
        public readonly string Label, Target;
        public readonly Item Tool=Item.None;
        public Item After=Item.None;
        internal const string ToolPrefix="hardwarebar:tool/";
        public bool IsTool {get{return Tool!=Item.None;}}
        Bitmap icon;
        readonly Dictionary<int,Bitmap> sizes=new Dictionary<int,Bitmap>();
        public Bitmap Icon
        {
            get{return icon;}
            set
            {
                if(Object.ReferenceEquals(value,icon))return;
                foreach(var cached in sizes.Values)cached.Dispose();
                sizes.Clear();
                if(icon!=null)icon.Dispose();
                icon=value;
            }
        }
        // Resting buttons use a native-pixel bitmap for each display. Never
        // fill a persistent cache with the intermediate hover animation sizes.
        internal Bitmap SizedIcon(int pixels)
        {
            if(icon==null || pixels==icon.Width || pixels<1 || pixels>256)return icon;
            Bitmap cached;
            if(sizes.TryGetValue(pixels,out cached))return cached;
            if(sizes.Count>=3)
            {
                foreach(var image in sizes.Values)image.Dispose();
                sizes.Clear();
            }
            return sizes[pixels]=ShortcutIcon.Fit(icon,pixels);
        }
        public bool Requested;
        // Transient shelf metadata is never serialized as a shortcut.
        internal ShelfApp App;
        internal string ProgramPath;
        internal bool Script {get{return !IsTool && QuickLink.IsScript(Target);}}
        public Shortcut(string name,string target)
        {
            Target=target;
            Label=String.IsNullOrWhiteSpace(name)?QuickLink.SuggestName(target):name.Trim();
            Label=Label.Replace('\t',' ').Replace('\r',' ').Replace('\n',' ');
        }
        public Shortcut(Item tool)
        {
            var entry=ToolPicker.Find(tool);
            if(entry==null)throw new ArgumentException("Unknown toolbar tool.");
            Tool=tool;Label=entry.Name;Target=ToolPrefix+tool;
        }
        public string Badge
        {
            get {
                var value=Label.TrimStart();
                return value.Length==0?"?":StringInfo.GetNextTextElement(value).ToUpperInvariant();
            }
        }
    }

    internal static class QuickLink
    {
        internal static bool SameTarget(string first,string second)
        {
            return string.Equals(first,second,PathLike(first)?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal);
        }
        internal static bool IsScript(string s)
        {
            if(String.IsNullOrWhiteSpace(s) || !PathLike(s))return false;
            try{
                string ext=Path.GetExtension(s).ToLowerInvariant();
                return ext==".ps1" || ext==".cmd" || ext==".bat" || ext==".py";
            }catch(ArgumentException){return false;}
        }
        // Arguments come from the explicit local file picker, never from usage
        // history. Use the default PowerShell policy without evaluating text.
        internal static System.Diagnostics.ProcessStartInfo Launch(string normalized)
        {
            if(IsScript(normalized) && normalized.EndsWith(".ps1",StringComparison.OrdinalIgnoreCase))
                return new System.Diagnostics.ProcessStartInfo {
                    FileName=Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"),
                    UseShellExecute=false,Arguments="-NoProfile -File \""+normalized+"\"",
                    WorkingDirectory=Path.GetDirectoryName(normalized)
                };
            var start=new System.Diagnostics.ProcessStartInfo(normalized){UseShellExecute=true};
            if(IsScript(normalized))start.WorkingDirectory=Path.GetDirectoryName(normalized);
            return start;
        }
        public static string Normalize(string target)
        {
            string s=(target??"").Trim().Trim('"').Trim();
            if(s.Length==0 || s.Any(char.IsControl))
                throw new ArgumentException("Choose an app, file or folder, or enter a website.");
            if(PathLike(s))
            {
                string path=Path.GetFullPath(Environment.ExpandEnvironmentVariables(s));
                if(!File.Exists(path) && !Directory.Exists(path))
                    throw new ArgumentException("That file or folder could not be found.");
                return path;
            }
            if(!s.Contains("://") && !s.Contains(":") && s.Split('/')[0].Contains("."))s="https://"+s;
            Uri u;
            if(Uri.TryCreate(s,UriKind.Absolute,out u) && (u.Scheme=="https" || u.Scheme=="http")
                && u.Host.Length>0 && u.UserInfo.Length==0)return u.AbsoluteUri;
            throw new ArgumentException("Choose an existing file or folder, or enter an http or https website.");
        }
        static bool PathLike(string s)
        {
            return (s.Length>=3 && char.IsLetter(s[0]) && s[1]==':' && (s[2]=='\\'||s[2]=='/'))
                || s.StartsWith(@"\\",StringComparison.Ordinal) || s.StartsWith("%",StringComparison.Ordinal);
        }
        public static string SuggestName(string normalized)
        {
            Uri u;
            if(Uri.TryCreate(normalized,UriKind.Absolute,out u) && !u.IsFile)
                return u.Host.StartsWith("www.",StringComparison.OrdinalIgnoreCase)?u.Host.Substring(4):u.Host;
            string name=Path.GetFileName(normalized.TrimEnd('\\','/'));
            if(name.Length==0)return normalized;
            string ext=Path.GetExtension(name).ToLowerInvariant();
            if(ext==".lnk"||ext==".url"||ext==".exe")name=Path.GetFileNameWithoutExtension(name);
            return name;
        }
    }

    internal static class ShortcutStore
    {
        internal static readonly string FileName=Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData),"HardwareBar","shortcuts.txt");

        // Store separately from the layout. Resetting positions must never clear pins.
        const string Version="# Hardware Bar shortcuts v2";
        public static List<Shortcut> Read(string path,Settings config=null)
        {
            var result=new List<Shortcut>();
            bool exists=File.Exists(path);
            string[] rows=exists?File.ReadAllLines(path):new string[0];
            bool legacy=rows.FirstOrDefault()!=Version;
            if(!exists && config!=null && !config.Hidden.Contains(Item.Countdown))
                result.Add(new Shortcut(Item.Countdown));
            foreach(string row in rows)
            {
                int tab=row.IndexOf('\t');
                if(tab<1||tab==row.Length-1)continue;
                string[] fields=row.Substring(tab+1).Split('\t');
                if(fields.Length>2)continue;
                string target=fields[0];
                if(target.Any(char.IsControl))continue;
                Shortcut link;
                if(target.StartsWith(Shortcut.ToolPrefix,StringComparison.Ordinal))
                {
                    var tool=ToolPicker.Parse(target.Substring(Shortcut.ToolPrefix.Length));
                    if(tool==Item.None || result.Any(s=>s.Tool==tool))continue;
                    link=new Shortcut(tool);
                }
                else
                {
                    if(result.Any(s=>QuickLink.SameTarget(s.Target,target)))continue;
                    link=new Shortcut(row.Substring(0,tab),target);
                }
                Item pos;
                if(fields.Length==2 && Enum.TryParse(fields[1],out pos) && pos>Item.Grip && pos<Item.None &&
                   pos!=Item.Divider && pos!=link.Tool && pos.ToString()==fields[1])link.After=pos;
                result.Add(link);
            }
            // Move the two formerly fixed buttons once. A saved empty list is intentional.
            if(legacy && config!=null)
                foreach(Item tool in new[]{Item.Clips,Item.Search})
                    if(!config.Hidden.Contains(tool) && !result.Any(s=>s.Tool==tool))
                        result.Add(new Shortcut(tool));
            return result;
        }
        public static void Write(string path,IEnumerable<Shortcut> links)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                File.WriteAllLines(temp,new[]{Version}.Concat(links.Select(s=>s.Label+"\t"+s.Target+(s.After==Item.None?"":"\t"+s.After))),new UTF8Encoding(false));
                if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
            }
            finally {if(File.Exists(temp))File.Delete(temp);}
        }
    }
}
