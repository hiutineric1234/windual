using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace HardwareBar
{
    // Windows owns the desktop. No timer or startup code reapplies a wallpaper.
    // Only the explicit Apply / Restore actions call these methods.
    internal static class Wallpaper
    {
        [ComImport,Guid("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD")]
        class DesktopWallpaper {}
        [ComImport,Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDesktopWallpaper
        {
            void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitor,[MarshalAs(UnmanagedType.LPWStr)] string file);
            [return:MarshalAs(UnmanagedType.LPWStr)] string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitor);
            [return:MarshalAs(UnmanagedType.LPWStr)] string GetMonitorDevicePathAt(uint index);
            uint GetMonitorDevicePathCount();
            void GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitor,IntPtr bounds);
            void SetBackgroundColor(uint color);
            uint GetBackgroundColor();
            void SetPosition(int fit);
            int GetPosition();
            void SetSlideshow(IntPtr items);
            IntPtr GetSlideshow();
            void SetSlideshowOptions(uint options,uint interval);
            void GetSlideshowOptions(out uint options,out uint interval);
            void AdvanceSlideshow(IntPtr monitor,int direction);
            uint GetStatus();
        }
        [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern bool SystemParametersInfo(uint action,uint size,string path,uint flags);

        internal static readonly string Backup=Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData),"Windual","PreviousWallpaper-v1.txt");
        internal sealed class Snapshot
        {
            public int Position;
            public uint Color;
            public readonly Dictionary<string,string> Pictures=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            public bool Matches(string path)
            {
                return Pictures.Count>0 && Pictures.Values.All(s=>String.Equals(s,path,StringComparison.OrdinalIgnoreCase));
            }
            internal string[] Lines()
            {
                var lines=new List<string>{"Windual wallpaper 1",Position.ToString(CultureInfo.InvariantCulture),
                    Color.ToString(CultureInfo.InvariantCulture)};
                foreach(var pair in Pictures){lines.Add(pair.Key);lines.Add(pair.Value);}
                return lines.ToArray();
            }
            internal static Snapshot Parse(string[] lines)
            {
                var s=new Snapshot();
                if(lines.Length<5 || lines.Length>131 || lines.Length%2!=1 || lines[0]!="Windual wallpaper 1" ||
                    !int.TryParse(lines[1],out s.Position) || s.Position<0 || s.Position>5 ||
                    !uint.TryParse(lines[2],out s.Color) || s.Color>0xffffff)throw new InvalidDataException();
                for(int i=3;i<lines.Length;i+=2)
                {
                    var path=lines[i+1];
                    if(String.IsNullOrWhiteSpace(lines[i]) || s.Pictures.ContainsKey(lines[i]) ||
                        (path.Length!=0 && (!Path.IsPathRooted(path) || path.IndexOfAny(Path.GetInvalidPathChars())>=0)))
                        throw new InvalidDataException();
                    s.Pictures.Add(lines[i],path);
                }
                return s;
            }
        }

        static Snapshot Read(IDesktopWallpaper desktop)
        {
            var s=new Snapshot{Position=desktop.GetPosition(),Color=desktop.GetBackgroundColor()};
            uint count=desktop.GetMonitorDevicePathCount();
            if(count<1 || count>64)throw new InvalidDataException();
            for(uint i=0;i<count;i++)
            {
                string monitor=desktop.GetMonitorDevicePathAt(i);
                s.Pictures.Add(monitor,desktop.GetWallpaper(monitor)??"");
            }
            return s;
        }
        internal static Snapshot Current()
        {
            var desktop=(IDesktopWallpaper)new DesktopWallpaper();
            try{return Read(desktop);}
            finally{Marshal.FinalReleaseComObject(desktop);}
        }

        static void Save(Snapshot before)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Backup));
            string temp=Backup+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                File.WriteAllLines(temp,before.Lines());
                Snapshot.Parse(File.ReadAllLines(temp));
                if(File.Exists(Backup))File.Replace(temp,Backup,null);
                else File.Move(temp,Backup);
            }
            finally{if(File.Exists(temp))File.Delete(temp);}
        }

        // Explorer can acknowledge a request before it replaces the wallpaper.
        // Poll only on the worker that handled the explicit button click.
        static bool Confirm(Func<Snapshot,bool> matches)
        {
            for(int i=0;i<16;i++)
            {
                if(matches(Current()))return true;
                System.Threading.Thread.Sleep(125);
            }
            return matches(Current());
        }
        static readonly object sync=new object();
        internal static string Change(string path,bool restore)
        {
            if(!System.Threading.Monitor.TryEnter(sync))return "Another wallpaper change is in progress.";
            try{return ChangeCore(path,restore);}
            finally{System.Threading.Monitor.Exit(sync);}
        }
        // Keep personal paths out of the shared appearance file and error UI.
        static string ChangeCore(string path,bool restore)
        {
            try
            {
                var desktop=(IDesktopWallpaper)new DesktopWallpaper();
                try
                {
                    var before=Read(desktop);
                    if(!restore && before.Matches(path))return "Afterglow is already on all displays.";
                    if((desktop.GetStatus()&2)!=0 ||
                        Convert.ToInt32(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Wallpapers","BackgroundType",0))>1)
                        return "Choose Picture or Solid color in Windows before switching.";
                    if(!restore)
                    {
                        if(!File.Exists(path))return "Afterglow.png is missing.";
                        Save(before);
                        desktop.SetWallpaper(null,path);
                        if(!Confirm(s=>s.Matches(path)))return "Windows did not update every display. Try Restore.";
                        return "Applied Afterglow to all displays.";
                    }
                    if(!File.Exists(Backup) || new FileInfo(Backup).Length>512*1024)
                        return "No previous wallpaper is available.";
                    var saved=Snapshot.Parse(File.ReadAllLines(Backup));
                    var unique=saved.Pictures.Values.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                    if(unique.Length>1 && (saved.Pictures.Count!=before.Pictures.Count ||
                        saved.Pictures.Keys.Any(k=>!before.Pictures.ContainsKey(k))))
                        return "Reconnect the original displays before restoring.";
                    if(unique.Any(f=>f.Length>0 && !File.Exists(f)))
                        return "The previous wallpaper file is unavailable.";
                    if(unique.Contains(""))
                    {
                        if(!SystemParametersInfo(0x14,0,"",3))
                            return "Windows could not restore the solid background.";
                        desktop.SetBackgroundColor(saved.Color);
                    }
                    if(unique.Length==1 && unique[0].Length>0)desktop.SetWallpaper(null,unique[0]);
                    else if(unique.Length>1)
                        foreach(var entry in saved.Pictures)
                            if(entry.Value.Length>0)desktop.SetWallpaper(entry.Key,entry.Value);
                    if(before.Position!=saved.Position)desktop.SetPosition(saved.Position);
                    bool ok=Confirm(after=>unique.Length==1?after.Matches(unique[0]):saved.Pictures.All(k=>
                        after.Pictures.ContainsKey(k.Key) && String.Equals(after.Pictures[k.Key],k.Value,StringComparison.OrdinalIgnoreCase)));
                    return ok?"Previous background restored.":"Windows could not restore every display.";
                }
                finally{Marshal.FinalReleaseComObject(desktop);}
            }
            catch(Exception){return "Windows couldn't change the wallpaper. Check Personalization.";}
        }
    }
}
