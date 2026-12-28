using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace HardwareBar
{
    internal enum BarAlignment { Split, Left, Right }

    internal sealed class Settings
    {
        static readonly string FileName=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"HardwareBar","layout.txt");
        public HashSet<Item> Hidden=new HashSet<Item>{Item.Fan,Item.Disk,Item.Vram,Item.Microphone,Item.Actions};
        public bool Both, OnTop=true, HideFullscreen=true;
        public bool FullWidth=true, ShowSeconds=true;
        public bool UsePicPick=PicPick.Installed,WindualCapture=true;
        public BarEdge Edge=BarEdge.Top;
        public BarAlignment Alignment=BarAlignment.Split;
        public int Zoom=100, Seconds=2, CaptureKeyMode;
        public int Background, Accent, Opacity=100, IconSize=100, Alert=2;
        public int TimerTone, TimerLevel=80, TimerPlays=1;
        public int Motion=2, InterfaceLevel=30, AppRows=1;
        public GameMode Gaming=GameMode.Quiet;
        public string OutputA="",OutputB="";
        public string ConvertFrom="USD", ConvertTo=Exchange.RegionDefault();
        public bool Rounded=true, RememberClips, Glass=true;
        public bool ClipPictures, MaskClips;
        public bool GroupTools=true, RunningApps=true, HideWindowsBar;
        public int Suggestions=2;
        public int ColorStyle, Material;
        public bool SyncBrowser=true, SyncIme=true;
        public bool LiquidGlass=true, LightTint=true, Refraction=true, PointerLight=true;
        public int GlassSource; // auto, Afterglow only, wallpaper only
        internal long ClipPauseUntil; // UTC ticks only. Never write clipboard contents.
        public double X=1,Y=0;
        public string Target="";
        public static double Relative(double offset,double range)
        {
            if(range<=0 || offset<8) return 0;
            if(offset>range-8) return 1;
            return offset/range;
        }
        public Screen Preferred()
        {
            return Screen.AllScreens.FirstOrDefault(s=>s.DeviceName==Target || Monitors.Id(s)==Target) ??
                (Target.Length>0 ? Screen.PrimaryScreen :
                    Screen.AllScreens.OrderBy(s=>s.Primary).ThenBy(s=>s.Bounds.Top).First());
        }
        static double Parse(string s)
        {
            double d=double.Parse(s,CultureInfo.InvariantCulture);
            if(!(d>=0 && d<=1))throw new FormatException();
            return d;
        }
        public static Settings Load()
        {
            try { return ParseLines(File.ReadAllLines(FileName)); }
            catch { return new Settings(); }
        }
        internal static Settings ParseLines(string[] a)
        {
            try {
                var o=new Settings { Target=a[0],Both=bool.Parse(a[1]),OnTop=bool.Parse(a[2]),HideFullscreen=bool.Parse(a[3]),
                    Zoom=int.Parse(a[4]),Seconds=int.Parse(a[5]),X=Parse(a[6]),Y=Parse(a[7]) };
                if(!new[]{85,100,115,130}.Contains(o.Zoom) || !new[]{1,2,5}.Contains(o.Seconds)) return new Settings();
                o.Hidden.Clear();
                foreach(string name in a[8].Split(','))
                { Item i; if(Enum.TryParse(name,out i)) o.Hidden.Add(i); }
                // Each added line is optional so older layouts keep their settings.
                bool flag;
                if(a.Length>9 && bool.TryParse(a[9],out flag)) o.FullWidth=flag;
                if(a.Length>10 && bool.TryParse(a[10],out flag)) o.ShowSeconds=flag;
                BarEdge edge;
                BarAlignment alignment;
                if(a.Length>11 && Enum.TryParse(a[11],out edge) && Enum.IsDefined(typeof(BarEdge),a[11]))
                    o.Edge=edge;
                if(a.Length>12 && Enum.TryParse(a[12],out alignment) && Enum.IsDefined(typeof(BarAlignment),a[12]))
                    o.Alignment=alignment;
                if(a.Length>13 && bool.TryParse(a[13],out flag)) o.UsePicPick=flag;
                o.Background=Option(a,14,0,Theme.Bases.Length-1,0);
                o.Accent=Option(a,15,0,Theme.Accents.Length-1,0);
                o.Opacity=Option(a,16,60,100,100);
                o.IconSize=Option(a,17,80,120,100);
                if(a.Length>18 && bool.TryParse(a[18],out flag))o.Rounded=flag;
                o.Alert=Option(a,19,0,2,2);
                if(a.Length>20 && bool.TryParse(a[20],out flag))o.RememberClips=flag;
                // Older versions exposed the microphone by default. It now lives in Sound.
                if(a.Length<=21)
                {
                    if(o.Hidden.Contains(Item.Actions))o.Hidden.Add(Item.Countdown);
                    o.Hidden.Add(Item.Microphone);o.Hidden.Add(Item.Actions);
                }
                o.TimerTone=Option(a,22,0,1,0);
                o.TimerLevel=Option(a,23,0,100,80);
                o.TimerPlays=Option(a,24,1,3,1);
                o.Motion=Option(a,25,0,2,2);
                o.InterfaceLevel=Option(a,26,0,100,30);
                if(a.Length>28 && a[27]!=a[28]){o.OutputA=a[27];o.OutputB=a[28];}
                if(a.Length>30 && a[29]!=a[30] && Exchange.Names.ContainsKey(a[29]) && Exchange.Names.ContainsKey(a[30]))
                {o.ConvertFrom=a[29];o.ConvertTo=a[30];}
                o.Gaming=(GameMode)Option(a,31,0,2,(int)GameMode.Quiet);
                if(a.Length>32 && bool.TryParse(a[32],out flag))o.Glass=flag;
                if(a.Length>33 && bool.TryParse(a[33],out flag))o.WindualCapture=flag;
                o.AppRows=Option(a,34,0,2,1);
                o.CaptureKeyMode=Option(a,35,0,2,0);
                if(a.Length>36 && bool.TryParse(a[36],out flag))o.ClipPictures=flag;
                if(a.Length>37 && bool.TryParse(a[37],out flag))o.MaskClips=flag;
                long until;
                if(a.Length>38 && o.RememberClips && long.TryParse(a[38],NumberStyles.None,CultureInfo.InvariantCulture,out until)
                    && until>0 && until<=DateTime.MaxValue.Ticks)o.ClipPauseUntil=until;
                if(a.Length>39 && bool.TryParse(a[39],out flag))o.GroupTools=flag;
                if(a.Length>40 && bool.TryParse(a[40],out flag))o.RunningApps=flag;
                o.Suggestions=Option(a,41,0,3,2);
                if(a.Length>42 && bool.TryParse(a[42],out flag))o.HideWindowsBar=flag;
                o.ColorStyle=Option(a,43,0,ColorStyles.Custom,a.Length<=43 && !o.Glass?ColorStyles.Custom:0);
                o.Material=Option(a,44,0,2,0);
                if(a.Length>45 && bool.TryParse(a[45],out flag))o.SyncBrowser=flag;
                if(a.Length>46 && bool.TryParse(a[46],out flag))o.SyncIme=flag;
                if(a.Length>47 && bool.TryParse(a[47],out flag))o.LiquidGlass=flag;
                if(a.Length>48 && bool.TryParse(a[48],out flag))o.LightTint=flag;
                if(a.Length>49 && bool.TryParse(a[49],out flag))o.Refraction=flag;
                if(a.Length>50 && bool.TryParse(a[50],out flag))o.PointerLight=flag;
                o.GlassSource=Option(a,51,0,2,0);
                return o;
            } catch {return new Settings();}
        }
        static int Option(string[] lines,int index,int min,int max,int fallback)
        {
            int n;
            return lines.Length>index && int.TryParse(lines[index],out n) && n>=min && n<=max?n:fallback;
        }
        internal string[] ToLines()
        {
            return new[]{Target,Both.ToString(),OnTop.ToString(),HideFullscreen.ToString(),
                Zoom.ToString(),Seconds.ToString(),X.ToString(CultureInfo.InvariantCulture),
                Y.ToString(CultureInfo.InvariantCulture),string.Join(",",Hidden),
                FullWidth.ToString(),ShowSeconds.ToString(),Edge.ToString(),Alignment.ToString(),UsePicPick.ToString(),
                Background.ToString(),Accent.ToString(),Opacity.ToString(),IconSize.ToString(),
                Rounded.ToString(),Alert.ToString(),RememberClips.ToString(),"GroupedControls",
                TimerTone.ToString(),TimerLevel.ToString(),TimerPlays.ToString(),Motion.ToString(),InterfaceLevel.ToString(),OutputA,OutputB,ConvertFrom,ConvertTo,((int)Gaming).ToString(),Glass.ToString(),WindualCapture.ToString(),AppRows.ToString(),CaptureKeyMode.ToString(),
                ClipPictures.ToString(),MaskClips.ToString(),ClipPauseUntil.ToString(CultureInfo.InvariantCulture),
                GroupTools.ToString(),RunningApps.ToString(),Suggestions.ToString(),HideWindowsBar.ToString(),
                ColorStyle.ToString(),Material.ToString(),SyncBrowser.ToString(),SyncIme.ToString(),
                LiquidGlass.ToString(),LightTint.ToString(),Refraction.ToString(),PointerLight.ToString(),GlassSource.ToString()};
        }
        public void Save()
        {
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(FileName));
                File.WriteAllLines(FileName,ToLines());
            } catch(IOException){} catch(UnauthorizedAccessException){}
        }
    }
}
