using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Linq;
using HardwareBar;
using Pin=HardwareBar.Shortcut;

internal static class Check
{
    [StructLayout(LayoutKind.Sequential)]
    struct Info { public int Size,L,T,R,B,WL,WT,WR,WB,Flags; }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr h,ref Info info);
    static Rectangle Work(Screen s)
    {
        var info=new Info{Size=Marshal.SizeOf(typeof(Info))};
        if(!GetMonitorInfo(Host.Monitor(s),ref info))throw new Exception("GetMonitorInfo failed");
        return Rectangle.FromLTRB(info.WL,info.WT,info.WR,info.WB);
    }
    static void Pump(int ms)
    {
        var until=DateTime.UtcNow.AddMilliseconds(ms);
        while(DateTime.UtcNow<until){Application.DoEvents();Thread.Sleep(15);}
    }
    [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr window,uint msg,IntPtr wparam,IntPtr lparam);
    static void ClickNotice(TimerNotice panel,bool repeat)
    {
        var point=new IntPtr(((panel.Height*96/128)<<16)+panel.Width*(repeat?78:214)/292);
        SendMessage(panel.Handle,0x201,new IntPtr(1),point);
        SendMessage(panel.Handle,0x202,IntPtr.Zero,point);
    }
    static void Assert(bool pass, string label)
    {
        if(!pass)throw new InvalidOperationException(label);
        Console.WriteLine("PASS  "+label);
    }
    static void TestLaunchers(string output,Reading sample)
    {
        Assert(Host.ShortcutKeys(Keys.S,shift:true).SequenceEqual(new[]{Keys.LWin,Keys.LShiftKey,Keys.S}),
            "Screen snip chord without issuing input");
        var mappings=new[]{"[Setting]","SelectCapture=21149","[HotKeys3]","FullScreenCapture=11249","SelectCapture=11149","[Placement]"};
        Assert(PicPick.RegionKeys(mappings).SequenceEqual(new[]{Keys.PrintScreen}),"PicPick Region uses plain Print Screen in this profile");
        Assert(PicPick.RegionKeys(new[]{"[HotKeys3]","SelectCapture=21149"}).SequenceEqual(new[]{Keys.LShiftKey,Keys.PrintScreen}),
            "PicPick factory Region mapping");
        Assert(PicPick.RegionKeys(new[]{"[HotKeys3]","SelectCapture=11100"})==null &&
            PicPick.RegionKeys(new[]{"[HotKeys3]","FullScreenCapture=11249"})==null,"Unassigned or missing Region does not send a key");
        foreach(bool picpick in new[]{true,false})
        {
            var test=new Settings {UsePicPick=picpick,FullWidth=true,Edge=BarEdge.Left,Zoom=85};
            var reload=Settings.ParseLines(test.ToLines());
            Assert(reload.UsePicPick==picpick && reload.Edge==BarEdge.Left && reload.Zoom==85,"Screenshot provider and layout round trip");
        }
        if(PicPick.Installed)
        {
            string ini=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"PicPick","picpick.ini");
            if(File.Exists(ini))
            {
                var chord=PicPick.RegionKeys(File.ReadLines(ini));
                Console.WriteLine("Local PicPick Region shortcut (read-only): "+(chord==null?"unavailable":String.Join(" + ",chord)));
            }
            Console.WriteLine("Toolbar currently uses PicPick: "+Settings.Load().UsePicPick);
        }
        string local=Path.Combine(Environment.SystemDirectory,"notepad.exe");
        var pins=new List<Pin>{
            new Pin("記事本",QuickLink.Normalize(local)),
            new Pin("Folder",QuickLink.Normalize(output)),
            new Pin("",QuickLink.Normalize("example.com/folder?v=1&test=2"))};
        Assert(pins[2].Label=="example.com" && pins[2].Target=="https://example.com/folder?v=1&test=2","Website shortcut");
        var path=Path.Combine(output,"pins-test.txt");
        ShortcutStore.Write(path,pins);
        var stored=ShortcutStore.Read(path);
        Assert(stored.Count==3 && stored[0].Label=="記事本" && stored[1].Target==output && stored[2].Target==pins[2].Target,"Save and load shortcuts");
        stored.Reverse();stored.RemoveAt(1);stored[0]=new Pin("Updated",stored[0].Target);
        ShortcutStore.Write(path,stored);
        stored=ShortcutStore.Read(path);
        Assert(stored.Count==2 && stored[0].Label=="Updated" && stored[1].Target==local,"Reorder, edit and unpin");
        foreach(string bad in new[]{"","file:///C:/example.exe","javascript:void(0)","this is not a target"})
        {
            try {QuickLink.Normalize(bad); throw new Exception("Invalid target accepted");}
            catch(ArgumentException) {}
        }
        var defaults=new Settings();
        foreach(var pin in pins)pin.Icon=ShortcutIcon.Load(pin.Target);
        Assert(pins[0].Icon!=null && pins[1].Icon!=null && pins[2].Icon==null,"Local icons and web fallback");
        var example=new Strip(defaults.Hidden,true,BarEdge.Top,1440,BarAlignment.Split,pins);
        using(var img=new Bitmap(example.Width,example.LogicalHeight))
        using(var g=Graphics.FromImage(img)){
            example.Draw(g,sample,1,Item.None);
            img.Save(Path.Combine(output,"Shortcuts.png"),ImageFormat.Png);
        }
        foreach(var pin in pins)if(pin.Icon!=null)pin.Icon.Dispose();
        foreach(int n in new[]{0,1,3,10,48})
        foreach(int length in new[]{0,720,1080,1440,2560})
        foreach(BarEdge edge in new[]{BarEdge.Top,BarEdge.Left,BarEdge.Right})
        foreach(BarAlignment a in new[]{BarAlignment.Left,BarAlignment.Split,BarAlignment.Right})
        foreach(int mask in new[]{0,1,2,3,4,5,6,7}){
            var hidden=new HashSet<Item>(defaults.Hidden);
            if((mask&1)!=0)hidden.Add(Item.Screenshot);
            if((mask&2)!=0)hidden.Add(Item.AddShortcut);
            if((mask&4)!=0)foreach(Item i in Enum.GetValues(typeof(Item)))if(i<Item.Divider)hidden.Add(i);
            var bar=new Strip(hidden,true,edge,length,a,Enumerable.Repeat(pins[0],n).ToList());
            var list=bar.Cells.OrderBy(t=>bar.Vertical?t.Y:t.X);
            int end=0;
            foreach(var cell in list)
            {
                if((bar.Vertical?cell.Y:cell.X)<end || cell.X+cell.W>bar.Width || cell.Y+cell.H>bar.LogicalHeight ||
                    bar.Hit(cell.X+cell.W/2f,cell.Y+cell.H/2f)!=cell.Kind)
                    throw new Exception("Shortcut overlap at "+cell.Kind+" "+edge+" "+a+" "+length+" "+mask);
                end=bar.Vertical?cell.Y+cell.H:cell.X+cell.W;
            }
            if(bar.Cells.Any(t=>t.Kind==Item.MoreShortcuts)!=(n>bar.VisiblePins))throw new Exception("Overflow mismatch");
        }
        Assert(true,"1,800 shortcut layouts, hit targets and overflow");
        var work=Screen.PrimaryScreen.WorkingArea;
        using(var dialog=new ShortcutDialog("","",new Point(work.Right-1,work.Top+5)))
        using(var image=new Bitmap(dialog.Width,dialog.Height))
        {
            Assert(work.Contains(dialog.Bounds),"Editor fits on screen");
            dialog.Opacity=0;
            dialog.Shown+=delegate {
                dialog.DrawToBitmap(image,dialog.ClientRectangle);
                image.Save(Path.Combine(output,"Editor.png"),ImageFormat.Png);
                var fields=dialog.Controls.OfType<Panel>().SelectMany(f=>f.Controls.OfType<TextBox>());
                fields.Single(f=>f.AccessibleName=="Target").Text="https://example.com";
                dialog.AcceptButton.PerformClick();
                if(dialog.DialogResult!=DialogResult.OK)dialog.Close();
            };
            Assert(dialog.ShowDialog()==DialogResult.OK && dialog.TargetText=="https://example.com/" &&
                dialog.LabelText=="example.com","Editor creates a website shortcut from pasted text");
        }
    }
    static void TestGlass()
    {
        var previous=Theme.Current;
        try
        {
            var cfg=new Settings{Glass=false,ColorStyle=ColorStyles.Custom,Background=4,Accent=3,Opacity=80,IconSize=110};
            Theme.Current=Settings.ParseLines(cfg.ToLines());
            Assert(!Theme.Current.Glass && Theme.Surface==Theme.Bases[4] &&
                Theme.Accent==Theme.Accents[3],"Custom appearance survives restart");
            Theme.Current=Settings.ParseLines(cfg.ToLines().Take(32).ToArray());
            Assert(Theme.Current.Glass && Theme.Current.Background==4 && Theme.Current.Accent==3 &&
                Theme.Current.Opacity==80 && Theme.Current.IconSize==110,"Glass retains legacy palette and sizing");
            Assert(Theme.Surface==WindowsGlass.Base && Theme.Accent==WindowsGlass.Accent &&
                Theme.Accent.GetBrightness()>.55f,"Glass reads a legible Windows accent");
            using(var image=new Bitmap(82,1440,PixelFormat.Format32bppPArgb))
            using(var g=Graphics.FromImage(image))
            {
                var area=new Rectangle(0,0,image.Width,image.Height);
                WindowsGlass.Background(g,area,true,false,true);
                g.Flush();
                Color c=image.GetPixel(38,382);
                Assert(c.A>100 && c.A<240 && c!=image.GetPixel(38,1340),"Native glass preserves alpha and vertical color");
                g.Clear(Color.Transparent);
                WindowsGlass.Background(g,area,true,false,false);
                g.Flush();
                Assert(image.GetPixel(38,382).A==255,"Opaque fallback remains readable");
                Theme.Current.Glass=false;
                Assert(Theme.Surface==WindowsGlass.Base && Theme.Accent==WindowsGlass.Accent,
                    "Solid preserves the chosen Windows accent");
                Theme.Current.ColorStyle=ColorStyles.Custom;
                Assert(Theme.Surface==Theme.Bases[4] && Theme.Accent==Theme.Accents[3],
                    "Switching back restores the original palette");
            }
        }
        finally{Theme.Current=previous;}
    }
    static void TestFeatures()
    {
        TestGlass();
        Assert(Windual.LumaPath(@"C:\Windual\HardwareBar")==@"C:\Windual\Luma\Luma.exe","Windual uses the paired Luma folder");
        long ms=1000;
        var t=new Countdown(()=>ms){Duration=30};
        t.Start();ms+=5300;t.Pause();ms+=90000;
        Assert(t.State==Countdown.Stage.Paused && t.Seconds==25 && !t.Check(),"Timer pause excludes idle time");
        t.Start();ms+=24699;
        Assert(t.Seconds==1 && !t.Check(),"Timer resume keeps fractional time");
        ms+=1;
        Assert(t.Check() && t.Finished && !t.Check() && t.FinishAge==0 && t.Seconds==0,"Countdown ends exactly once");
        ms+=12000;Assert(t.FinishAge==12 && t.Finished,"End animation stops and leaves Done visible");
        t.Start();Assert(t.Seconds==30 && !t.Finished,"Timer repeat");
        t.Reset();t.Duration=0;t.Start();
        Assert(!t.Active && Countdown.Clock(86399)=="23:59:59","Timer clear and duration limits");
        var cfg=new Settings{Background=4,Accent=3,IconSize=110,Opacity=70,Alert=1,TimerTone=1,TimerLevel=46,TimerPlays=3,Rounded=false};
        var saved=Settings.ParseLines(cfg.ToLines());
        Assert(saved.Background==4 && saved.Accent==3 && saved.IconSize==110 && saved.Opacity==70 &&
            !saved.Rounded && !saved.RememberClips && saved.Alert==1 && saved.TimerTone==1 && saved.TimerLevel==46 && saved.TimerPlays==3,"Appearance and timer options persist");
        var prior=cfg.ToLines().Take(24).ToArray();
        Assert(Settings.ParseLines(prior).TimerPlays==1 && Settings.ParseLines(prior.Concat(new[]{"90"}).ToArray()).TimerPlays==1,
            "Existing and invalid timer counts play once");
        Assert(Countdown.DurationText(3661)=="1 hr 1 min 1 sec" && Countdown.DurationText(60)=="1 min","Compact timer labels");
        foreach(int tone in new[]{0,1})
        {
            var wav=TimerSound.Cue(tone,100);
            var low=TimerSound.Cue(tone,40);
            var off=TimerSound.Cue(tone,0);
            Assert(BitConverter.ToInt32(wav,0)==0x46464952 && BitConverter.ToInt16(wav,22)==2 &&
                BitConverter.ToInt32(wav,24)==48000 && wav.Length>192044 && wav.Length<576044,"Embedded stereo timer sound "+tone);
            int peak=0;
            for(int i=44;i<wav.Length;i+=2)
            {
                int v=BitConverter.ToInt16(wav,i);
                peak=Math.Max(peak,Math.Abs(v));
                if(BitConverter.ToInt16(low,i)!=v*40/100 || BitConverter.ToInt16(off,i)!=0)
                    throw new Exception("Per-timer gain");
            }
            Assert(peak>8000 && peak<32000,"Audible cue without clipped samples at 100%, independent gain and mute "+tone);
            int samples=low.Length-44;
            int gap=48000*4*160/1000;
            foreach(int times in new[]{1,2,3})
            {
                var seq=TimerSound.Cue(tone,40,times);
                Assert(seq.Length==44+samples*times+gap*(times-1) && BitConverter.ToInt32(seq,4)==seq.Length-8 &&
                    BitConverter.ToInt32(seq,40)==seq.Length-44,"Correct WAVE length for tone "+tone+" played "+times+" times");
                int pos=44;
                for(int i=0;i<times;i++)
                {
                    if(i>0)for(int k=0;k<gap;k++)if(seq[pos++]!=0)throw new Exception("Sound gap");
                    for(int k=44;k<low.Length;k++)if(seq[pos++]!=low[k])throw new Exception("Missing or altered timer sound");
                }
                if(pos!=seq.Length)throw new Exception("Unexpected extra timer sound");
            }
            Assert(TimerSound.Cue(tone,40,999).Length==44+3*samples+gap*2,"Alert bounded to three full plays");
            using(var muted=new TimerSound())
            {
                Assert(muted.Play(new Settings{TimerPlays=3,Alert=0}) && muted.PlaybackSeconds==0 &&
                    muted.Play(new Settings{TimerPlays=3,Alert=2,TimerLevel=0}) && muted.PlaybackSeconds==0,
                    "No plays for visual mode or volume zero");
            }
        }
        SuiteTests.Run();
        ClipTests.Run();
        ClipTransferTests.Run();
        using(var clips=new ClipHistory())
        {
            Assert(!clips.Enabled,"Clipboard listener defaults off");
            for(int i=0;i<25;i++)clips.Remember("Example "+i);
            clips.Remember("Example 10");clips.Remember(" ");clips.Remember(new string('x',16385));
            Assert(clips.Entries.Count==20 && clips.Entries[0].Text=="Example 10" &&
                !clips.Entries.Any(e=>e.Text=="Example 1"),"Recent text size, deduplication and order");
            clips.Forget(clips.Entries[0].Id);Assert(clips.Entries.Count==19,"Remove a history entry");
            clips.Clear();Assert(clips.Entries.Count==0,"Clear clipboard history");
        }
        double seconds=0;
        var series=new PerformanceHistory(()=>seconds);
        for(int i=0;i<=180;i++){seconds=i;series.Add(new Reading{Cpu=i%100,Ram=8,Total=32,Down=i,Up=i*2});}
        var points=series.Series(Item.Net);
        Assert(points.Count==61 && points.First().Age==60 && points.Last().Second==360 &&
            series.Series(Item.Ram).Last().First==25,"60-second graphs and ring rollover");
        seconds+=61;Assert(series.Series(Item.Cpu).Count==0,"Graphs discard old readings");
    }
    static void ToolLayout(string output,Reading reading)
    {
        string path=Path.Combine(output,"mixed-tools.txt");
        var hardware=ToolbarGroups.Hardware;
        var controls=ToolbarGroups.Controls;
        var shortcuts=ToolPicker.All.Select(e=>e.Kind).ToArray();
        var all=hardware.Concat(controls).Concat(shortcuts).ToList();
        Assert(all.Count==all.Distinct().Count() && shortcuts.SequenceEqual(new[]{Item.Countdown,Item.Clips,Item.Search,Item.Music,Item.Calculator}) &&
            controls.Contains(Item.Display) && controls.Contains(Item.Sound) && controls.Contains(Item.Input) &&
            !all.Contains(Item.Microphone) && !all.Contains(Item.Actions),"Hardware, Shortcuts and Controls are disjoint");
        var old=new Settings();
        string legacyPath=Path.Combine(output,"legacy-tool-list.txt");
        File.WriteAllLines(legacyPath,new[]{"Clipboard\thardwarebar:tool/Clips","Old menu\thardwarebar:tool/Actions",
            "Old controls\thardwarebar:tool/Quick","Old keyboard\thardwarebar:tool/Input","Duplicate\thardwarebar:tool/Clips"});
        var imported=ShortcutStore.Read(legacyPath,old);
        Assert(imported.Count==2 && imported.Count(s=>s.Tool==Item.Clips)==1 && imported.Count(s=>s.Tool==Item.Search)==1,
            "Existing buttons migrate to shortcuts exactly once");
        imported.Clear();
        ShortcutStore.Write(legacyPath,imported);
        Assert(ShortcutStore.Read(legacyPath,old).Count==0,"Unpinned tools stay removed on reload");
        var neverSaved=ShortcutStore.Read(Path.Combine(output,Guid.NewGuid().ToString("N")),old);
        Assert(neverSaved.Select(p=>p.Tool).SequenceEqual(shortcuts.Take(3)),"Timer, Clipboard and Search start in Shortcuts");
        var timer=new Pin(Item.Countdown);
        var links=new List<Pin>{timer,new Pin("Example","https://example.org"),new Pin(Item.Clips)};
        timer.After=Item.Display;
        ShortcutStore.Write(path,links);
        File.AppendAllLines(path,new[]{"Duplicate\thardwarebar:tool/Countdown","Bad\thardwarebar:tool/0",
            "Bad\thardwarebar:tool/Cpu","Bad\thardwarebar:tool/Unknown"});
        var loaded=ShortcutStore.Read(path);
        Assert(loaded.Count==3 && loaded[0].After==Item.Display && loaded[0].Tool==Item.Countdown &&
            loaded[1].Tool==Item.None && loaded[2].Tool==Item.Clips,"Mixed list persistence and allowlisted tools");
        var cfg=Settings.Load();
        cfg.Hidden.Remove(Item.Display);cfg.Hidden.Remove(Item.Sound);cfg.Hidden.Remove(Item.Clips);
        foreach(var edge in new[]{BarEdge.Top,BarEdge.Left,BarEdge.Right})
        {
            var s=new Strip(cfg.Hidden,true,edge,edge==BarEdge.Top?2560:1440,BarAlignment.Split,loaded);
            var first=s.Cells.Single(c=>c.Kind==Item.Display);
            var middle=s.Cells.Single(c=>c.Kind==Item.FirstPin);
            var last=s.Cells.Single(c=>c.Kind==Item.Sound);
            Assert((s.Vertical?first.Y+first.H==middle.Y && middle.Y+middle.H==last.Y:
                first.X+first.W==middle.X && middle.X+middle.W==last.X) &&
                !s.Cells.Any(c=>c.Kind==Item.Clips),"Tool between Display and Sound without duplicate controls on "+edge);
        }
        foreach(var edge in new[]{BarEdge.Top,BarEdge.Left,BarEdge.Right})
        {
            var s=new Strip(new HashSet<Item>(),true,edge,edge==BarEdge.Top?2400:1440,BarAlignment.Split,neverSaved);
            var visible=s.Cells.OrderBy(c=>s.Vertical?c.Y:c.X).Select(c=>c.Kind).Where(k=>k!=Item.Divider).ToList();
            var expected=hardware.Concat(new[]{Item.Screenshot,Item.FirstPin,(Item)101,(Item)102,Item.AddShortcut}).Concat(controls);
            Assert(visible.SequenceEqual(expected),"Exactly three groups in order on "+edge);
        }
        var chosen=ToolPicker.All.Select(t=>new Pin(t.Kind)).ToList();
        for(int n=0;n<16;n++)chosen.Add(new Pin("Web","https://example.org"));
        foreach(int length in new[]{0,1,720,1080,1440,2560})
        foreach(var edge in new[]{BarEdge.Top,BarEdge.Left,BarEdge.Right})
        {
            var s=new Strip(cfg.Hidden,true,edge,length,BarAlignment.Split,chosen);
            int end=0;
            foreach(var c in s.Cells.OrderBy(c=>s.Vertical?c.Y:c.X))
            {
                if((s.Vertical?c.Y:c.X)<end || s.Hit(c.X+c.W/2f,c.Y+c.H/2f)!=c.Kind)
                    throw new Exception("Overlapping tool "+c.Kind);
                end=s.Vertical?c.Y+c.H:c.X+c.W;
            }
            if(s.Cells.Any(c=>c.Kind==Item.MoreShortcuts)!=(s.VisiblePins<chosen.Count))throw new Exception("Tools overflow");
        }
        Assert(true,"Variable-width tool placement and overflow");
        var side=new Strip(cfg.Hidden,true,BarEdge.Left,1694,BarAlignment.Split,neverSaved);
        var camera=side.Cells.Single(c=>c.Kind==Item.Screenshot);
        var plus=side.Cells.Single(c=>c.Kind==Item.AddShortcut);
        var clock=side.Cells.Single(c=>c.Kind==Item.FirstPin);
        Assert(camera.Y<clock.Y && clock.Y<plus.Y,"Countdown shortcut between camera and plus");
        var countdown=new Countdown();
        var saved=Theme.Current;
        Theme.Current=cfg;
        using(var image=new Bitmap(side.Width,side.LogicalHeight))
        using(var g=Graphics.FromImage(image))
        {
            side.Draw(g,reading,1,Item.None,countdown);
            image.Save(Path.Combine(output,"WithTimer.png"),ImageFormat.Png);
            countdown.Start();
            side.Draw(g,reading,1,Item.None,countdown);
            image.Save(Path.Combine(output,"RunningTimer.png"),ImageFormat.Png);
        }
        Theme.Current=saved;
    }
    [STAThread] static int Main(string[] args)
    {
        try {
            Host.Init();Application.EnableVisualStyles();
            if(args.Contains("--live-only"))return TestDesktop();
            TestFeatures();
            var output=args[0];
            StyleTests.Run(output);
            ShelfTests.Run(output);
            if(args.Contains("--shelf-only"))return 0;
            CaptureTests.Run(output);
            ActivityTests.Run(output);
            if(args.Contains("--capture-only"))return 0;
            Experience.Tests(output);
            GameTests.Run(output);
            var c=new Settings();
            var strip=new Strip(c.Hidden);
            var legacy=Settings.ParseLines(c.ToLines().Take(9).ToArray());
            Assert(legacy.FullWidth && legacy.Edge==BarEdge.Top && legacy.ShowSeconds,"Existing layouts upgrade to full width");
            var stamp=new DateTime(2026,12,26,9,8,7);
            Assert(strip.TimeLabel(stamp)=="09:08:07" && new Strip(c.Hidden,false).TimeLabel(stamp)=="09:08","Clock seconds switch");
            var saved=new Settings{ShowSeconds=false,Edge=BarEdge.Right,Alignment=BarAlignment.Left};
            var again=Settings.ParseLines(saved.ToLines());
            Assert(!again.ShowSeconds && again.Edge==BarEdge.Right && again.Alignment==BarAlignment.Left,"Preference round trip");
            Reading d;
            using(var w=new WindowsStats()) using(var g=new GpuStats()) {
                Program.Sample(w,g);Thread.Sleep(1250);
                d=Program.Sample(w,g);
            }
            Console.WriteLine(d.Tip(Item.Cpu)+"\n"+d.Tip(Item.Gpu)+"\n"+d.Tip(Item.Ram)+"\n"+d.Tip(Item.Net)+"\n"+d.Tip(Item.Sound));
            Assert(d.Cpu>=0 && d.Cpu<=100 && d.Ram>0 && d.Total>=d.Ram,"CPU and RAM");
            Assert(d.Gpu>=0 && d.Gpu<=100 && d.Heat>0 && d.Vram>0 && d.Level>=0,"GPU, temperature, VRAM and sound");
            Assert(d.Down>=0 && d.Up>=0 && d.Read>=0 && d.Write>=0,"Network and disk speeds");
            Assert(Reading.Speed(1750)=="1.8KB/s" && Reading.Speed(double.NaN)=="–","Rate formatting");
            TestLaunchers(output,d);ToolLayout(output,d);
            foreach(var cell in strip.Cells)
                if(strip.Hit(cell.X+cell.W/2f)!=cell.Kind)throw new Exception("Hit testing "+cell.Kind);
            Assert(strip.Hit(-1)==Item.Grip,"Button hit tests");
            foreach(var scale in new[]{1f,1.5f})
            {
                var full=new Strip(new HashSet<Item>());
                using(var img=new Bitmap((int)Math.Ceiling(full.Width*scale),(int)Math.Ceiling(Strip.Height*scale)))
                using(var graph=Graphics.FromImage(img)) {
                    full.Draw(graph,d,scale,Item.Quick);
                    img.Save(Path.Combine(output,"all"+Math.Round(scale*100)+".png"),ImageFormat.Png);
                }
                foreach(BarEdge edge in new[]{BarEdge.Top,BarEdge.Left,BarEdge.Right})
                foreach(BarAlignment alignment in new[]{BarAlignment.Left,BarAlignment.Right,BarAlignment.Split})
                {
                    var mode=new Strip(c.Hidden,true,edge,edge==BarEdge.Top?2560:1440,alignment);
                    foreach(var cell in mode.Cells)
                        if(mode.Hit(cell.X+cell.W/2f,cell.Y+cell.H/2f)!=cell.Kind)throw new Exception("Docked hit test "+cell.Kind);
                    int width=(int)Math.Ceiling(mode.Width*scale),height=(int)Math.Ceiling(mode.LogicalHeight*scale);
                    if(alignment!=BarAlignment.Split)continue;
                    using(var img=new Bitmap(width,height))
                    using(var graph=Graphics.FromImage(img)) {
                        mode.Draw(graph,d,scale,Item.None);
                        img.Save(Path.Combine(output,edge.ToString()+Math.Round(scale*100)+".png"),ImageFormat.Png);
                    }
                }
            }
            foreach(var screen in Screen.AllScreens)
            {
                float scale=Toolbar.FitFloating(Host.DpiScale(screen),screen.WorkingArea.Width,strip.Width);
                string name=Host.DisplayName(screen);
                Console.WriteLine(name+" | "+scale+" | "+screen.WorkingArea);
                int width=(int)Math.Ceiling(strip.Width*scale),height=(int)Math.Ceiling(Strip.Height*scale);
                Assert(width<screen.WorkingArea.Width && height<screen.WorkingArea.Height,"Toolbar fits "+name);
                using(var img=new Bitmap(width,height))
                using(var graph=Graphics.FromImage(img))
                {
                    strip.Draw(graph,d,scale,Item.None);
                    img.Save(Path.Combine(output,"bar"+Math.Round(scale*100)+".png"),ImageFormat.Png);
                }
                Flyout.CheckPanels(screen,d,output);
                Assert(true,"All local panels, signed coordinates, DPI, edges and mouse gestures on "+name);
            }
            if(args.Contains("--render-only"))return 0;
            return TestDesktop();
        }
        catch(Exception e) {Console.Error.WriteLine(e);return 1;}
    }
    static int TestDesktop()
    {
        try {
            var target=Settings.Load().Preferred();
            var before=Work(target);
            using(var ev=new EventWaitHandle(false,EventResetMode.AutoReset))
            using(var app=new Controller(ev))
            {
                app.Config.FullWidth=false;
                app.Config.Both=true;
                foreach(Screen screen in Screen.AllScreens)
                    using(var bar=new Toolbar(app,screen))
                    {
                        foreach(var x in new[]{0,.5,1})
                        foreach(var y in new[]{0,1})
                        foreach(var z in new[]{85,100,115,130})
                        {
                            app.Config.Zoom=z;app.Config.X=x;app.Config.Y=y;
                            bar.Place();
                            if(!screen.Bounds.Contains(bar.Bounds)) throw new Exception("Position outside monitor "+bar.Bounds);
                        }
                    }
                Assert(true,"Display anchors and size settings");
                app.Config.Zoom=100;app.Config.X=1;app.Config.Y=0;
                app.Config.FullWidth=true;app.Config.Both=false;
                // On startup a previously maximized window can cover the display until
                // Explorer has applied the appbar reservation and the next desktop scan.
                Pump(850);
                var bar1=app.TestBar;
                Assert(bar1!=null && bar1.Reserved,"Appbar registered after display transition");
                // Complete the simulated size change and shell reservation before measuring a panel.
                bar1.Place();Pump(400);
                app.Config.Alert=0;
                app.OpenPanel(bar1,Item.Calculator,bar1.AnchorFor(bar1.FindButton(Item.Calculator)));Pump(280);
                var calc=Application.OpenForms.OfType<Flyout>().Single();
                for(int i=0;i<10 && !calc.IsDisposed && calc.Opacity<1;i++)Pump(45);
                Console.WriteLine("Calculator bounds "+calc.Bounds+" work "+Work(target)+" visible "+calc.Visible+" opacity "+calc.Opacity);
                Assert(calc.Visible && calc.Opacity==1 && Work(target).Contains(calc.Bounds),"Animated calculator finishes on selected monitor");
                calc.OpenConversionForTest();Pump(230);
                Assert(calc.convert && calc.Visible && Work(target).Contains(calc.Bounds),"Open currency tab on selected monitor");
                calc.TestCurrencyMath();
                Assert(true,"Currency keys and operators stay inside the open panel");
                calc.ClickPin();
                app.ToggleForTest();
                Assert(!bar1.Visible && !bar1.Reserved && !calc.Visible,"Manual hide releases space and keeps the pinned panel");
                ev.Set();Pump(850);
                Assert(app.TestBar==bar1 && bar1.Visible && bar1.Reserved && calc.Visible && calc.Pinned,
                    "Start reattaches the same toolbar with its pinned calculator");
                ev.Set();Pump(650);
                Assert(app.TestBar==bar1 && bar1.Visible && calc.Visible && !calc.IsDisposed,
                    "Reopening an already visible toolbar keeps its windows");
                var coverage=new DesktopState{League=42,Video=new VideoWindow{Pid=19,Handle=new IntPtr(333),Original=target.Bounds}};
                coverage.Covered.Add(target.Bounds);
                var priorMode=app.Config.Gaming;bool priorHide=app.Config.HideFullscreen;
                app.Config.Gaming=GameMode.Quiet;app.Config.HideFullscreen=true;
                app.UpdateDesktop(coverage);
                Assert(!bar1.Visible && !calc.Visible && app.SamplingPaused && bar1.Reserved,
                    "Quiet suspends the worker and hides a pinned panel without changing the work area");
                app.UpdateDesktop(new DesktopState());
                Assert(bar1.Visible && calc.Visible && calc.Pinned && !app.SamplingPaused,
                    "Leaving fullscreen resumes the bar and its pinned calculator");
                app.Config.Gaming=priorMode;app.Config.HideFullscreen=priorHide;
                app.ClosePanel(true);Pump(100);
                app.OpenPanel(bar1,Item.Music,bar1.AnchorFor(bar1.FindButton(Item.Music)));Pump(520);
                var audio=Application.OpenForms.OfType<Flyout>().Single();
                Assert(audio.Visible && audio.Text=="Music" && Work(target).Contains(audio.Bounds),"Music panel and read-only Windows sessions");
                audio.ClickRow("Playback source");Pump(300);
                Assert(audio.Text=="Playback source" && Work(target).Contains(audio.Bounds),"Source picker remains on display");
                audio.ClickBack();Pump(200);app.ClosePanel(true);Pump(100);
                app.OpenPanel(bar1,Item.Countdown,bar1.AnchorFor(bar1.FindButton(Item.Countdown)));Pump(140);
                var action=Application.OpenForms.OfType<Flyout>().Single();
                action.StartExample();Pump(80);
                Assert(app.Features.Timer.Active && action.Pinned,"Timer shortcut opens a pinnable countdown");
                app.OpenPanel(bar1,Item.Cpu,bar1.AnchorFor(Item.Cpu));Pump(160);
                var stats=Application.OpenForms.OfType<Flyout>().Single(w=>w!=action);
                stats.ClickPin();
                Assert(action.Visible && stats.Pinned && !stats.Bounds.IntersectsWith(action.Bounds),
                    "Two pinned panels coexist on selected monitor");
                app.ClosePanel();
                Pump(1450);
                Assert(action.Visible && stats.Visible && app.Features.Timer.Finished,"Silent countdown expires with two pinned panels");
                Assert(!Application.OpenForms.OfType<TimerNotice>().Any(),"Open countdown is the only completion card");
                app.Features.Timer.Reset();app.ClosePanel(true);Pump(120);
                Assert(stats.IsDisposed && action.IsDisposed,"Close pinned panels");
                app.OpenPanel(bar1,Item.Countdown,bar1.AnchorFor(bar1.FindButton(Item.Countdown)));Pump(120);
                var countdownPanel=Application.OpenForms.OfType<Flyout>().Single();
                countdownPanel.ClickRow("Preview alert");Pump(340);
                var preview=Application.OpenForms.OfType<TimerNotice>().Single();
                Assert(preview.Visible && preview.Text=="Timer preview" && Work(target).Contains(preview.Bounds) &&
                    !preview.Bounds.IntersectsWith(countdownPanel.Bounds) && countdownPanel.Visible &&
                    !app.Features.Timer.Active && Form.ActiveForm!=preview && Host.GetForegroundWindow()!=preview.Handle,"Preview is silent, nonactivating and outside timer");
                ClickNotice(preview,false);Pump(80);
                Assert(preview.IsDisposed && !app.Features.Timer.Active,"Preview closes without changing countdown");
                app.ClosePanel(true);Pump(160);
                app.Features.Timer.Start();Pump(1320);
                var done=Application.OpenForms.OfType<TimerNotice>().Single();
                Assert(app.Features.Timer.Finished && done.Visible && done.Text=="Time’s up" && Work(target).Contains(done.Bounds) &&
                    Form.ActiveForm!=done && Host.GetForegroundWindow()!=done.Handle,"Timer alert lands on its own display without taking focus");
                ClickNotice(done,true);Pump(110);
                Assert(done.IsDisposed && app.Features.Timer.State==Countdown.Stage.Running,"Repeat starts the same countdown");
                Pump(1170);
                var repeated=Application.OpenForms.OfType<TimerNotice>().Single();
                ClickNotice(repeated,false);Pump(110);
                Assert(repeated.IsDisposed && !app.Features.Timer.Active,"Dismiss clears timer and alert");
                if(!app.Config.Hidden.Contains(Item.Sound))
                {
                    app.Config.Zoom=85;app.Config.Edge=BarEdge.Left;bar1.Place();Pump(280);
                    app.OpenPanel(bar1,Item.Sound,bar1.AnchorFor(Item.Sound));Pump(350);
                    var sound=Application.OpenForms.OfType<Flyout>().Single();
                    Assert(sound.Visible && Work(target).Contains(sound.Bounds) && sound.AudioLoaded,
                        "Live Sound panel on selected display "+sound.Bounds);
                    sound.ClickRow("Quick switch");Pump(290);
                    Assert(sound.Text=="Quick switch" && Work(target).Contains(sound.Bounds),"Audio pair picker on the same display without switching devices");
                    sound.ClickBack();Pump(200);
                    sound.ClickMixer();Pump(400);
                    Assert(sound.Visible && Work(target).Contains(sound.Bounds) && sound.MixerLoaded,
                        "Live App mixer in the same window "+sound.Bounds);
                    sound.ClickBack();Pump(180);
                    Assert(sound.Visible && sound.AudioLoaded && Work(target).Contains(sound.Bounds),"Sound back navigation");
                    sound.ClickRow("Microphone");Pump(300);
                    Assert(sound.Text=="Input device" && Work(target).Contains(sound.Bounds),"Microphone choices stay in Sound");
                    sound.ClickBack();Pump(200);
                    sound.ClickRow("Output device");Pump(250);
                    Assert(sound.Text=="Output device" && Work(target).Contains(sound.Bounds),"Speaker choices stay in Sound");
                    sound.ClickBack();Pump(200);
                    sound.ClickPin();Pump(90);
                    app.OpenPanel(bar1,Item.Display,bar1.AnchorFor(Item.Display));Pump(550);
                    var display=Application.OpenForms.OfType<Flyout>().Single(f=>f!=sound);
                    Assert(sound.Pinned && sound.AudioLoaded && display.Text=="Display" && Work(target).Contains(display.Bounds) &&
                        !display.Bounds.IntersectsWith(sound.Bounds),"Independent pinned Sound and Display with no overlap");
                    display.ClickRow("Game + video");Pump(180);
                    Assert(display.Text=="Game + video" && Work(target).Contains(display.Bounds),"Game settings open within Display");
                    display.ClickBack();Pump(200);
                    display.ClickRow("Projection mode");Pump(100);
                    Assert(display.Text=="Project" && Work(target).Contains(display.Bounds),"Projection choices stay in Display");
                    display.ClickBack();Pump(220);
                    Assert(display.Text=="Display" && sound.Text=="Sound","Display back navigation stays separate from Sound");
                    app.OpenPanel(bar1,Item.Display,bar1.AnchorFor(Item.Display));Pump(50);
                    Assert(display.IsDisposed && sound.Visible,"Repeat click closes Display without closing pinned Sound");
                    sound.ClickPin();
                    app.OpenPanel(bar1,Item.Sound,bar1.AnchorFor(Item.Sound));Pump(50);
                    Assert(sound.IsDisposed,"Repeat click closes the panel");
                    app.Config.Zoom=100;
                }
                foreach(var edge in new[]{BarEdge.Top,BarEdge.Left,BarEdge.Right,BarEdge.Top}) {
                    app.Config.Edge=edge;bar1.Place();Pump(400);
                    var work=Work(bar1.Target);var bounds=bar1.Bounds;
                    Console.WriteLine("Edge "+edge+" bar "+bounds+" work "+work);
                    Assert(bar1.Reserved && !work.IntersectsWith(bounds) && bar1.Target.Bounds.Contains(bounds),"Shell reservation "+edge);
                    foreach(var item in new[]{Item.Sound,Item.Date,Item.Display})
                    {
                        if(app.Config.Hidden.Contains(item))continue;
                        using(var pop=new Flyout(bar1.AnchorFor(item),item,()=>app.Current,true,app.Pins,IntPtr.Zero))
                            Assert(work.Contains(pop.Bounds) && !bounds.IntersectsWith(pop.Bounds),item+" beside "+edge);
                    }
                    if(edge==BarEdge.Top)Assert(bounds.Width==bar1.Target.Bounds.Width && bounds.Top==bar1.Target.Bounds.Top,"Full top span");
                    else Assert((edge==BarEdge.Left?bounds.Left==bar1.Target.Bounds.Left:bounds.Right==bar1.Target.Bounds.Right),"Side position");
                }
                bar1.Attach(false);Pump(350);Assert(Work(target)==before,"Release on hide");
                bar1.Attach(true);Pump(1200);
                Assert(app.Current.Cpu>=0 && app.Current.Heat>0,"Live UI refresh");
            }
            Pump(300);Assert(Work(target)==before,"Release on exit");
            return 0;
        }
        catch(Exception e) {Console.Error.WriteLine(e); return 1;}
    }
}

namespace HardwareBar
{
    internal sealed partial class Controller
    {
        internal Toolbar TestBar { get {return bars.FirstOrDefault();} }
        internal void ToggleForTest(){Toggle();}
    }

    internal sealed partial class Flyout
    {
        [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr window,uint msg,IntPtr wparam,IntPtr lparam);
        void ClickPart(int x,int row)
        {
            var point=new IntPtr((Px(row)<<16)+Px(x));
            SendMessage(Handle,0x201,new IntPtr(1),point);
            SendMessage(Handle,0x202,IntPtr.Zero,point);
        }
        internal bool AudioLoaded {get{return page==Item.Sound && audioView==AudioView.Main && Text=="Sound" && outputs!=null && outputs.Count>0 &&
            parts.Any(p=>p.Hint!=null && p.Hint.StartsWith("Microphone\n")) && parts.Any(p=>p.Hint=="App mixer") && !parts.Any(p=>p.Hint=="Display");}}
        internal bool MixerLoaded {get{return page==Item.Sound && audioView==AudioView.Mixer && channels!=null;}}
        internal void OpenConversionForTest()
        {
            if(page!=Item.Calculator)throw new Exception("Unexpected active page");
            ClickPart(252,76);
        }
        internal void ClickMixer()
        {
            // Never click any device controls. Resolve the exact "App mixer" navigation row.
            var r=parts.Single(p=>p.Hint=="App mixer").Rect;
            ClickPart(r.X+12,r.Y+10);
        }
        internal void ClickBack()
        {
            var r=parts.Single(p=>p.Hint=="Back").Rect;
            ClickPart(r.X+12,r.Y+10);
        }
        internal void ClickPin()
        {
            var r=parts.Single(p=>p.Hint=="Pin panel" || p.Hint=="Unpin panel").Rect;
            ClickPart(r.X+12,r.Y+10);
        }
        internal void ClickRow(string label)
        {
            var r=parts.Single(p=>!p.Fixed && p.Hint!=null && (p.Hint==label || p.Hint.StartsWith(label+"\n"))).Rect;
            if(r.Top-offset<top || r.Bottom-offset>Height/scale-7)
                ScrollBy(r.Y-offset-top);
            ClickPart(r.X+22,r.Y+10-offset);
        }
        internal void StartExample()
        {
            if(page!=Item.Countdown)throw new Exception("Timer page");
            features.Timer.Duration=1;Build();
            var start=parts.Last(p=>!p.Fixed).Rect;
            ClickPart(start.X+90,start.Y+22);
            ClickPin();
        }
        // Inject example rows for image and input tests. Never invoke an actual hardware action.
        void Fixtures()
        {
            bt=true;wifi=false;level=42;audioReady=true;
            outputs=new List<AudioDevices.Device>{
                new AudioDevices.Device {Name="Speakers (Realtek Audio)",Current=true},
                new AudioDevices.Device {Name="Headphones (USB Audio)"},
                new AudioDevices.Device {Name="Display Audio (High Definition Audio)"},
                new AudioDevices.Device {Name="Digital Output (Realtek Audio)"}};
            channels=new List<AudioDevices.Channel>{
                new AudioDevices.Channel {Name="System sounds",Level=65},
                new AudioDevices.Channel {Name="Music",Level=30,Muted=true},
                new AudioDevices.Channel {Name="Browser",Level=78}};
            devices=new List<Radios.Device>{new Radios.Device{Name="Wireless headphones",Connected=true},
                new Radios.Device{Name="Keyboard"}};
            networks=new List<Networks.Network>{new Networks.Network{Name="Home",Detail="Connected",Signal=96,Connected=true},
                new Networks.Network{Name="Work",Detail="Saved",Saved=true,Signal=72}};
            network="Ethernet   ·   192.0.2.1";
            drives=new List<Removable.Drive>();
            displays.Add(new MonitorRow {Name="Display 1   ·   Monitor",Value=64,Status=null,Contrast=65,ContrastStatus=null});
            displays.Add(new MonitorRow {Name="Display 2   ·   Monitor",Value=35,Status=null,Contrast=75,ContrastStatus=null});
            micState=new Microphone.Snapshot {Level=58,Id="a"};
            micState.Inputs.Add(new Microphone.Input{Id="a",Name="USB microphone"});
            micState.Inputs.Add(new Microphone.Input{Id="b",Name="Wireless headset"});
            micPeak=.22f;
            apps=new List<Shortcut>{new Shortcut("Calculator","sample-calc"),new Shortcut("Notepad","sample-note")};
            Build();
        }
        void Picture(string path)
        {
            using(var img=new Bitmap(Width,Height))
            {
                DrawToBitmap(img,ClientRectangle);
                img.Save(path+".png",ImageFormat.Png);
            }
        }
        void Gestures()
        {
            parts.Clear();y=top;int v=-1,m=0;
            Slider("Test",42,n=>v=n,()=>m++);
            OnMouseDown(new MouseEventArgs(MouseButtons.Left,1,Px(100),Px(top+46),0));
            OnMouseUp(new MouseEventArgs(MouseButtons.Left,1,Px(370),Px(top+46),0));
            if(v!=100 || m!=0)throw new Exception("Slider mouse capture failed.");
            parts.Clear();y=top;
            Slider("Test",42,n=>v=n,()=>m++);
            OnMouseDown(new MouseEventArgs(MouseButtons.Left,1,Px(36),Px(top+15),0));
            OnMouseUp(new MouseEventArgs(MouseButtons.Left,1,Px(36),Px(top+15),0));
            if(v!=100 || m!=1)throw new Exception("Mute hit target failed.");
        }
        public static void CheckPanels(Screen screen,Reading d,string output)
        {
            Rectangle area=screen.WorkingArea;
            var a1=new PanelAnchor(new Rectangle(area.X,area.Y,82,area.Height),
                new Rectangle(area.X,area.Y+area.Height/2,82,40),BarEdge.Left,area,1);
            var tools=new List<Shortcut>();
            using(var clips=new ClipHistory(new TestClipPort()))
            using(var context=new BarTools(new Settings(),null,clips))
            {
                clips.Configure(true,false);
                if(!clips.Enable(true))throw new Exception("No synthetic clipboard");
                clips.Remember("Compare the two monitor layouts");
                using(var b=new Bitmap(400,170)){
                    using(var painter=Graphics.FromImage(b)){
                        painter.Clear(Color.MidnightBlue);
                        painter.FillEllipse(Brushes.MediumSlateBlue,140,10,150,150);
                    }
                    clips.Remember(new ClipEntry(ClipPicture.FromImage(b)));
                }
                clips.Remember("424242");
                using(var popup=new Flyout(a1,Item.Clips,()=>d,true,tools,IntPtr.Zero,context))
                {
                    popup.Picture(Path.Combine(output,"ClipsActive"));
                    popup.search.Text="424242";
                    if(!popup.search.UseSystemPasswordChar)throw new Exception("Mask private searches");
                    popup.search.Clear();
                    clips.Configure(true,true);
                    if(!popup.search.ReadOnly)throw new Exception("Search disabled while text is hidden");
                    popup.Picture(Path.Combine(output,"ClipsPrivate"));
                    clips.SetPause(clips.NewDeadline);
                    if(popup.search!=null || popup.parts.Count>6)throw new Exception("Clipboard pause did not remove rows");
                    popup.Picture(Path.Combine(output,"ClipsPaused"));
                    clips.SetPause(0);
                    if(popup.search==null || !popup.search.ReadOnly)throw new Exception("Resume did not keep mask preference");
                    if(popup.ConfirmClip(3) || !popup.ConfirmClip(3))throw new Exception("Confirm destructive clipboard changes");
                    clips.Suspend(true);
                    if(clips.Entries.Count!=0 || popup.search.Text.Length>0)throw new Exception("Purge clipboard panel on lock");
                }
            }
            using(var menu=new Flyout(a1,Item.AddShortcut,()=>d,true,tools,IntPtr.Zero))
            {
                menu.SelectTool=i=>{if(tools.RemoveAll(s=>s.Tool==i)==0)tools.Add(new Shortcut(i));};
                menu.Picture(Path.Combine(output,"Picker"));
                var first=menu.parts.First(p=>p.Hint!=null && p.Hint.StartsWith("Add shortcut for")).Rect;
                menu.ClickPart(first.X+20,first.Y+12);
                if(tools.Count!=1 || tools[0].Tool!=Item.Countdown || menu.features.Timer.Active)
                    throw new Exception("Picker must add timer without starting it");
                menu.Picture(Path.Combine(output,"PickerWithTimer"));
                menu.ClickPart(first.X+20,first.Y+12);
                if(tools.Count!=0)throw new Exception("Picker remove");
            }
            var savedTheme=Theme.Current;
            Theme.Current=Settings.Load();
            try
            {
                var inUse=ToolPicker.All.Select(t=>new Shortcut(t.Kind)).ToList();
                foreach(Item item in new[]{Item.Countdown,Item.Display,Item.Sound,Item.AddShortcut})
                using(var page=new Flyout(a1,item,()=>d,true,inUse,IntPtr.Zero,new BarTools(Theme.Current)))
                {
                    page.Fixtures();
                    page.Picture(Path.Combine(output,"Theme"+item));
                    if(item==Item.AddShortcut && page.parts.Count(p=>p.Hint=="Remove shortcut for Clipboard history")!=1)
                        throw new Exception("Clipboard must be available exactly once in Shortcuts");
                }
                foreach(float factor in new[]{1f,1.5f})
                {
                    var side=new Rectangle(area.X,area.Y,82,area.Height);
                    var a=new PanelAnchor(side,new Rectangle(area.X,area.Y+area.Height/2,82,40),BarEdge.Left,area,factor);
                    using(var card=new TimerNotice(null,a,new Rectangle[0],false,300,null))
                    {
                        if(!area.Contains(card.Bounds) || side.IntersectsWith(card.Bounds))throw new Exception("Alert position");
                        foreach(int frame in new[]{100,565,815,1500})
                        using(var bitmap=new Bitmap(card.Width,card.Height))
                        using(var graphics=Graphics.FromImage(bitmap))
                        {
                            card.Render(graphics,frame/1000d);
                            bitmap.Save(Path.Combine(output,"Notice"+(int)(factor*100)+"_"+frame+".png"),ImageFormat.Png);
                        }
                    }
                }
                var layout=new Strip(Theme.Current.Hidden,true,BarEdge.Top,1730,BarAlignment.Split,inUse);
                using(var bitmap=new Bitmap(layout.Width,layout.LogicalHeight))
                using(var graphics=Graphics.FromImage(bitmap))
                {
                    layout.Draw(graphics,d,1,Item.None);
                    bitmap.Save(Path.Combine(output,"ThemeStrip.png"),ImageFormat.Png);
                }
            }
            finally{Theme.Current=savedTheme;}
            foreach(float scale in new[]{1f,1.25f,1.5f,2f})
            foreach(BarEdge edge in new[]{BarEdge.Top,BarEdge.Left,BarEdge.Right})
            foreach(int dir in new[]{0,1,2})
            {
                bool side=edge!=BarEdge.Top;
                var bar=side?new Rectangle(edge==BarEdge.Left?area.Left:area.Right-82,area.Top,82,area.Height):
                    new Rectangle(area.Left,dir==2?area.Bottom-46:area.Top,area.Width,40);
                var button=new Rectangle(bar.Left+(side?0:dir*(bar.Width-35)/2),bar.Top+(side?dir*(bar.Height-35)/2:0),35,35);
                var a=new PanelAnchor(bar,button,edge,area,scale);
                var box=a.Fit((int)(356*a.Scale),(int)(590*a.Scale));
                if(!area.Contains(box) || bar.IntersectsWith(box))throw new Exception("Popup outside monitor "+box);
            }
            foreach(var scale in new[]{1f,1.5f})
            foreach(Item kind in Enum.GetValues(typeof(Item)))
            {
                if(kind<=Item.Grip || kind==Item.Divider || kind>=Item.None ||
                    kind==Item.Actions || kind==Item.Microphone || kind==Item.Quick)continue;
                var bar=new Rectangle(area.Left,area.Top,82,area.Height);
                var anchor=new PanelAnchor(bar,new Rectangle(bar.Left,bar.Bottom-160,82,35),BarEdge.Left,area,scale);
                long ms=0;
                var links=ToolPicker.All.Select(t=>new Shortcut(t.Kind)).ToList();
                using(var toolsContext=new BarTools(new Settings(),new Countdown(()=>ms)))
                using(var pop=new Flyout(anchor,kind,()=>d,true,links,IntPtr.Zero,toolsContext))
                {
                    pop.Fixtures();
                    if(!area.Contains(pop.Bounds) || bar.IntersectsWith(pop.Bounds))throw new Exception("Unanchored "+kind);
                    string path=Path.Combine(output,"Local"+kind+(int)(scale*100));
                    pop.Picture(path);
                    if(kind==Item.Countdown)
                    {
                        int previewCount=0;
                        pop.features.PreviewAlert=sender=>{previewCount++;return true;};
                        pop.ClickRow("Preview alert");
                        if(previewCount!=1 || pop.features.Timer.Active)throw new Exception("Preview must not start timer");
                        pop.features.Timer.Start();ms=115100;pop.Build();pop.Picture(path+"Running");
                        pop.ClickRow("Preview alert");
                        if(previewCount!=2 || pop.features.Timer.Seconds!=185)throw new Exception("Preview interrupted countdown");
                        ms=300000;pop.features.Timer.Check();ms+=1500;pop.TimerUpdated();pop.Picture(path+"Finished");
                    }
                    if(kind==Item.Sound)
                    {
                        if(!pop.AudioLoaded)throw new Exception("Sound rows");
                        pop.Gestures();pop.audioView=AudioView.Mixer;pop.history.Push(Item.Sound);pop.Build();
                        pop.Picture(path+"Mixer");
                    }
                    if(kind==Item.Wifi){pop.wifi=true;pop.Build();pop.Picture(path+"On");}
                    if(kind==Item.Search)
                    {
                        if(pop.parts.Any(p=>p.Hint!=null && p.Hint.StartsWith(Shortcut.ToolPrefix)))
                            throw new Exception("Tool leaked into app search");
                        pop.search.Text="Clipboard";
                        if(pop.firstResult!=null)throw new Exception("Duplicate clipboard in app search");
                        pop.search.Text="note";
                        if(pop.firstResult==null || pop.firstResult.Label!="Notepad")throw new Exception("Local app search");
                    }
                }
            }
        }
    }
}
