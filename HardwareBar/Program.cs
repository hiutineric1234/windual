using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using System.Reflection;

[assembly: AssemblyTitle("Windual")]
[assembly: AssemblyProduct("Windual")]
[assembly: AssemblyDescription("Desktop widgets and hardware controls")]
[assembly: AssemblyVersion("0.1.0.0")]

namespace HardwareBar
{
    internal static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            Host.Init();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if(args.Contains("--restore-taskbar")){WindowsTaskbar.Restore();return;}
            if(args.Contains("--enable-startup") || args.Contains("--disable-startup"))
            {
                try{Startup.Set(args.Contains("--enable-startup"));}
                catch(Exception){Environment.ExitCode=1;}
                return;
            }
            if(Windual.Forward(args))return;
            if(args.Contains("--video"))
            {
                if(!Windual.LaunchCapture("--video"))
                    MessageBox.Show("Video needs Windual Capture in the Capture folder.","Windual");
                return;
            }
            bool quiet=args.Contains("--startup") || args.Contains("--desktop") || args.Contains("--windual");
            bool home=args.Contains("--home") || (Windual.IsHost && args.Length==0);
            bool pair=quiet || home || args.Contains("--widgets") || args.Contains("--frequent");
            bool first;
            using(var capture=new DesktopCapture())
            using(var colors=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Windual_Colors_1"))
            using(var clips=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Windual_OpenClipboard_1"))
            using(var music=new EventWaitHandle(false,EventResetMode.AutoReset,DesktopPlayer.MusicEvent))
            using(var settings=new EventWaitHandle(false,EventResetMode.AutoReset,Windual.SettingsEvent))
            using(var activation=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\HardwareBar_Show_97a51",out first))
            {
                capture.Request(args);
                if(pair)
                {
                    string mode=quiet?"--desktop":args.Contains("--widgets")?"--widgets":args.Contains("--frequent")?"--frequent":"--home";
                    if(!Windual.OpenSection(mode) && !quiet)
                        MessageBox.Show("The desktop component is missing. The toolbar is still available.","Windual");
                }
                if(args.Contains("--settings"))settings.Set();
                if(args.Contains("--colors"))colors.Set();
                if(args.Contains("--music"))music.Set();
                if(args.Contains("--clipboard"))clips.Set();
                if(!first){
                    if(Windual.RequestsToolbar(args))activation.Set();
                    return;
                }
                using(var c=new Controller(activation,true,settings,music,clips,colors))
                {
                    c.EnableCaptureKey();
                    c.EnableDesktopLink();
                    c.EnableTaskbarMode();
                    capture.Listen(c.CaptureFromDesktop);
                    Application.Run(c);
                }
            }
        }
        internal static Reading Sample(WindowsStats windows,GpuStats gpu)
        {
            Reading data=new Reading();
            try {
                windows.Sample();
                data.Cpu=windows.Cpu;data.Ram=windows.RamUsed;data.Total=windows.RamTotal;
                data.Down=windows.Download;data.Up=windows.Upload;data.Read=windows.DiskRead;data.Write=windows.DiskWrite;
            } catch (Exception) { } // Keep controls available when a performance provider disappears.
            try {
                gpu.Sample();data.AppGpu=gpu.Shares;data.Gpu=gpu.Load;data.Vram=gpu.VramUsed;data.Capacity=gpu.VramTotal;data.Adapter=gpu.Name;
                data.Heat=gpu.Temperature;data.Fan=gpu.Fan;data.Clock=gpu.Clock;
            } catch (Exception) { }
            if(!Volume.Read(out data.Level,out data.Muted))data.Level=-1;
            data.Language=Host.Language();
            return data;
        }
    }

    internal sealed partial class Controller : ApplicationContext
    {
        public Settings Config=Settings.Load();
        public Reading Current=new Reading();
        readonly EventWaitHandle activation,musicRequest,clipRequest,colorRequest;
        readonly DesktopPlayer desktopPlayer;
        readonly ManualResetEvent stop=new ManualResetEvent(false);
        readonly Thread worker;
        readonly DesktopScan desktop=new DesktopScan();
        readonly AutoResetEvent samplingChange=new AutoResetEvent(false);
        volatile bool paused,appDemand;
        readonly System.Windows.Forms.Timer pulse=new System.Windows.Forms.Timer {Interval=500};
        readonly List<Toolbar> bars=new List<Toolbar>();
        readonly NotifyIcon tray=new NotifyIcon();
        readonly Control dispatcher=new Control();
        ContextMenuStrip menu;
        readonly List<Flyout> panels=new List<Flyout>();
        internal readonly BarTools Features;
        IntPtr previousWindow;
        Reading incoming;
        volatile int refresh, reposition;
        long lastTime=-1;
        bool hidden, disposed, clipPaused;
        readonly FeedbackPlayer feedback=new FeedbackPlayer();
        public Controller(EventWaitHandle show,bool liveSound=false,EventWaitHandle request=null,EventWaitHandle music=null,EventWaitHandle clips=null,EventWaitHandle colors=null)
        {
            activation=show;
            settingsRequest=request;
            dispatcher.CreateControl();
            Features=new BarTools(Config);
            musicRequest=music;clipRequest=clips;colorRequest=colors;
            if(music!=null)desktopPlayer=new DesktopPlayer(Features,OpenMusicFromDesktop);
            Features.Repaint=Restyle;
            if(liveSound)Features.PlaySound=cue=>{if(!disposed && !chime.IsPlaying)feedback.Play(cue,Config.InterfaceLevel);};
            InitializeAlerts();
            Theme.Current=Config;
            tray.Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            tray.Text="Windual";
            tray.MouseClick+=(o,e)=>{
                if(e.Button==MouseButtons.Right)ShowMenu(Cursor.Position);
                else if(e.Button==MouseButtons.Left)OpenFromTray();
            };
            tray.Visible=true;
            SystemEvents.DisplaySettingsChanged+=DisplayChanged;
            SystemEvents.UserPreferenceChanged+=PreferenceChanged;
            SystemEvents.PowerModeChanged+=PowerChanged;
            SystemEvents.SessionSwitch+=SessionChanged;
            LoadPins();
            Rebuild();
            pulse.Tick+=Tick; pulse.Start();
            worker=new Thread(Sampling) { Name="Hardware counters",IsBackground=true };
            worker.Start();
        }
        void Sampling()
        {
            using(var win=new WindowsStats())
            using(var gpu=new GpuStats())
            {
                bool first=true;
                var signals=new WaitHandle[]{stop,samplingChange};
                do {
                    if(paused)
                    {
                        if(WaitHandle.WaitAny(signals)==0)break;
                        first=true;
                        continue;
                    }
                    gpu.IncludeApps=appDemand;
                    Interlocked.Exchange(ref incoming,Program.Sample(win,gpu));
                    if(WaitHandle.WaitAny(signals,first?650:refresh*1000)==0)break;
                    first=false;
                }while(true);
            }
        }
        void DisplayChanged(object sender,EventArgs e)
        {
            if(disposed)return;
            try{dispatcher.BeginInvoke((Action)delegate{if(!disposed){Studio.Interrupt();RepositionSoon();}});}
            catch(InvalidOperationException){}
        }
        void PreferenceChanged(object sender,UserPreferenceChangedEventArgs e)
        {
            if(disposed)return;
            try
            {
                dispatcher.BeginInvoke((Action)delegate {
                    if(!disposed && WindowsGlass.Refresh())Restyle();
                });
            }
            catch(InvalidOperationException){}
        }
        void PowerChanged(object sender,PowerModeChangedEventArgs e)
        {
            if(disposed || (e.Mode!=PowerModes.Suspend && e.Mode!=PowerModes.Resume))return;
            try{dispatcher.BeginInvoke((Action)delegate{
                if(disposed)return;
                powerSuspended=e.Mode==PowerModes.Suspend;
                if(powerSuspended)ReleaseWindowsBar();
                else RepositionSoon();
            });}catch(InvalidOperationException){}
        }
        void SessionChanged(object sender,SessionSwitchEventArgs e)
        {
            bool locked=e.Reason==SessionSwitchReason.SessionLock || e.Reason==SessionSwitchReason.SessionLogoff ||
                e.Reason==SessionSwitchReason.ConsoleDisconnect || e.Reason==SessionSwitchReason.RemoteDisconnect;
            if(disposed || (!locked && e.Reason!=SessionSwitchReason.SessionUnlock &&
                e.Reason!=SessionSwitchReason.ConsoleConnect && e.Reason!=SessionSwitchReason.RemoteConnect))return;
            try{dispatcher.BeginInvoke((Action)delegate{
                if(disposed)return;
                if(locked){ReleaseWindowsBar();Studio.Interrupt();}
                Features.Clips.Suspend(locked);LockShelf(locked);
            });}catch(InvalidOperationException){}
        }
        public void RepositionSoon(){reposition=2;}
        void Tick(object sender,EventArgs e)
        {
            if(Features.Clips.ExpirePause()){Config.ClipPauseUntil=0;Config.Save();}
            if(clipPaused!=Features.Clips.Paused)
            {
                clipPaused=Features.Clips.Paused;
                foreach(var bar in bars)bar.Invalidate();
            }
            if(activation.WaitOne(0))ShowToolbar();
            if(colorRequest!=null && colorRequest.WaitOne(0))OpenSharedPanel(Item.Appearance);
            if(musicRequest!=null && musicRequest.WaitOne(0))OpenMusicFromDesktop();
            if(clipRequest!=null && clipRequest.WaitOne(0))OpenSharedPanel(Item.Clips);
            if(desktopPlayer!=null)desktopPlayer.Poll();
            if(desktopLink!=null)desktopLink.Poll();
            if(settingsRequest!=null && settingsRequest.WaitOne(0))OpenSettingsFromLuma();
            if(reposition>0 && --reposition==0) Rebuild();
            UpdateDesktop(desktop.Read(Features.Game.Adjustment.Window));
            PollShelf();CheckTaskbar();
        }
        internal bool SamplingPaused {get{return paused;}}
        internal void UpdateDesktop(DesktopState windows)
        {
            bool requested=panels.Any(p=>p.NeedsAppUsage);
            if(desktopLink!=null && desktopLink.DemandApps(requested))requested=false;
            if(appDemand!=requested){appDemand=requested;if(requested)samplingChange.Set();else Current.AppGpu=null;}
            var game=Features.Game;
            game.Update(windows,Config.Gaming,game.Now);
            bool suspend=game.Quiet && (hidden ||
                (Config.HideFullscreen && bars.All(b=>windows.Covered.Contains(b.Target.Bounds))));
            if(paused!=suspend)
            {
                paused=suspend;samplingChange.Set();
                if(paused)tray.Text="Windual   ·   Game + video";
            }
            var timer=Features.Timer;
            timer.Check();
            var next=Interlocked.Exchange(ref incoming,null);
            if(next!=null && !paused)
            {
                Current=next;
                Features.Trends.Add(next);
                tray.Text="Windual   CPU "+Reading.N(next.Cpu,"0","%")+"   GPU "+Reading.N(next.Gpu,"0","%")+"   "+Reading.N(next.Heat,"0","°C");
            }
            long time=DateTime.Now.Ticks/(Config.ShowSeconds?TimeSpan.TicksPerSecond:TimeSpan.TicksPerMinute);
            foreach(var bar in bars)
            {
                bool show=!hidden && !(Config.HideFullscreen && windows.Covered.Contains(bar.Target.Bounds));
                if(bar.Visible!=show)
                {
                    if(!show && finder!=null && finder.Source==bar)CloseFinder();
                    foreach(var panel in panels.Where(w=>w.SourceBar==bar).ToArray())
                    {
                        if(panel.Pinned)panel.ShowPinned(show);
                        else if(!show)panel.Close();
                    }
                    if(!show && notice!=null && notice.Bar==bar)HideNotice();
                    bar.Visible=show;
                }
                if(show && (next!=null || time!=lastTime))bar.Invalidate();
                else if(show && timer.State==Countdown.Stage.Running)bar.RedrawTimer();
            }
            lastTime=time;
        }
        // Reuse the existing bars and their pinned panels. A fullscreen app
        // still controls visibility on its own display through UpdateDesktop.
        void ShowToolbar()
        {
            if(disposed)return;
            if(bars.Count==0 || bars.Any(b=>b.IsDisposed))
            {
                hidden=false;
                Rebuild();
            }
            else if(hidden)Toggle();
        }
        void OpenFromTray()
        {
            if(!Windual.Available){Toggle();return;}
            ShowToolbar();
            Windual.OpenHome();
        }
        void Toggle()
        {
            ClosePanel();
            hidden=!hidden;
            if(hidden){HideNotice();ReleaseWindowsBar();}
            foreach(var bar in bars)bar.Attach(!hidden);
            foreach(var panel in panels.ToArray())panel.ShowPinned(!hidden && panel.SourceBar.Visible);
        }
        void OpenMusicFromDesktop(){OpenSharedPanel(Item.Music);}
        void OpenSharedPanel(Item item)
        {
            if(disposed || bars.Count==0)return;
            var existing=panels.FirstOrDefault(p=>p.SourceItem==item && p.Visible);
            if(existing!=null){existing.ReturnToRoot();existing.Activate();return;}
            var bar=bars.FirstOrDefault(b=>b.Target.DeviceName==Config.Preferred().DeviceName)??bars.First();
            if(hidden)Toggle();
            OpenPanel(bar,item,bar.AnchorFor(bar.FindButton(item)));
        }
        void Rebuild()
        {
            HideNotice();
            ClosePanel(true);
            Theme.Current=Features.Config=Config;
            if(publishingStyles)ColorStyles.Publish();
            shelf.Update(Pins,Config,windowList,recommended,knownPrograms);
            Features.Clips.Configure(Config.ClipPictures,Config.MaskClips);
            if(clipboardRuntime){Features.Clips.Enable(Config.RememberClips);Features.SyncClipPrivacy();}
            foreach(var bar in bars)bar.Dispose();
            bars.Clear();
            refresh=Config.Seconds;
            foreach(var screen in Config.Both?Screen.AllScreens:new[]{Config.Preferred()})
            {
                var bar=new Toolbar(this,screen);
                bars.Add(bar);
                bar.Attach(!hidden);
            }
        }
        public void SavePositions()
        {
            Config.Save();
            foreach(var bar in bars)bar.Place();
        }
        void Restyle()
        {
            if(publishingStyles)ColorStyles.Publish();
            if(desktopLink!=null)desktopLink.RefreshAppearance();
            foreach(var bar in bars)bar.Place();
            foreach(var window in panels.ToArray())window.Restyle();
        }
        public void ClosePanel(bool all=false)
        {
            CloseFinder();
            foreach(var window in panels.ToArray())
                if(all || !window.Pinned)window.Close();
        }
        public void OpenPanel(Toolbar bar,Item item,PanelAnchor anchor,AppPicker picker=null)
        {
            if(item==Item.Search){ToggleFinder(bar);return;}
            var existing=panels.FirstOrDefault(f=>f.SourceBar==bar && f.SourceItem==item);
            var currentWindow=Host.GetForegroundWindow();
            if(!panels.Any(f=>f.Handle==currentWindow))previousWindow=currentWindow;
            ClosePanel();
            if(existing!=null)
            {
                if(!existing.IsDisposed && existing.Pinned)
                {
                    existing.ReturnToRoot();
                    existing.BringToFront();existing.Activate();Features.Feedback(FeedbackCue.Open);
                }
                else Features.Feedback(FeedbackCue.Back);
                return;
            }
            var window=new Flyout(anchor,item,()=>Current,Config.ShowSeconds,Pins,previousWindow,Features,picker);
            window.SelectTool=ToggleTool;
            window.AddApp=p=>EditLink(null,p);
            window.OpenCapture=()=>Camera(bar.Target);
            window.OpenToolOptions=(tool,p)=>ToolMenu(bar,tool,p);
            window.OpenPinnedTool=tool=>{
                if(!window.Pinned && !panels.Any(f=>f.SourceBar==bar && f.SourceItem==tool && f.Pinned))
                    return false;
                OpenPanel(bar,tool,bar.AnchorFor(bar.FindButton(tool)));
                return true;
            };
            window.RestoreWindowsBar=()=>UseWindualBar(false);
            window.SourceBar=bar;window.SourceItem=item;
            panels.Add(window);
            window.FormClosed+=delegate{panels.Remove(window);if(!bar.IsDisposed)bar.Invalidate();};
            window.Show();
            if(!window.IsDisposed){window.Activate();bar.Invalidate();Features.Feedback(FeedbackCue.Open);}
        }
        internal bool PanelOpen(Toolbar bar,Item item)
        {
            if(item==Item.Search)return finder!=null && finder.Visible && finder.Source==bar;
            return panels.Any(f=>f.SourceBar==bar && f.SourceItem==item && f.Visible);
        }
        void OpenAt(Point p,Item item)
        {
            dispatcher.BeginInvoke((Action)delegate{
                if(hidden)Toggle();
                var screen=Screen.FromPoint(p);
                var bar=bars.FirstOrDefault(b=>b.Target.DeviceName==screen.DeviceName)??bars.First();
                OpenPanel(bar,item,bar.AnchorFor(bar.FindButton(item)));
            });
        }
        void Change(Action change, bool screens=false)
        {
            int oldKey=Config.CaptureKeyMode;
            bool oldCamera=Config.WindualCapture;
            change();Config.Save();hidden=false;
            RefreshShelf();
            if(oldKey!=Config.CaptureKeyMode || oldCamera!=Config.WindualCapture)ApplyCaptureKey();
            dispatcher.BeginInvoke((Action)delegate {
                if(screens) Rebuild();
                else {refresh=Config.Seconds;foreach(var bar in bars)bar.Attach(true);}
            });
        }
        static ToolStripMenuItem Add(ToolStripItemCollection into,string text,Action click=null,bool check=false)
        {
            var item=new ToolStripMenuItem(text) {Checked=check,Padding=new Padding(2,4,2,4)};
            if(click!=null)item.Click+=delegate {click();};
            into.Add(item);
            return item;
        }
        static readonly Dictionary<Item,string> Names=new Dictionary<Item,string> {
            {Item.Net,"Network speed"},{Item.Disk,"Disk read and write"},{Item.Ram,"Memory use"},{Item.Cpu,"CPU load"},
            {Item.Gpu,"GPU load"},{Item.Vram,"Video memory"},{Item.Heat,"GPU temperature"},{Item.Fan,"GPU fan speed"},
            {Item.Tray,"Hidden system tray icons"},{Item.Bluetooth,"Bluetooth"},{Item.Wifi,"Wi-Fi"},{Item.Display,"Display"},{Item.Sound,"Sound"},
            {Item.Eject,"Remove hardware"},{Item.Input,"Keyboard layouts"},
            {Item.Quick,"Toolbar settings"},{Item.Date,"Date and time"} };
        void ButtonMenu(ToolStripItemCollection items,Item[] group)
        {
            foreach(var key in group)
                Add(items,Names[key],()=>ToggleButton(key),!Config.Hidden.Contains(key));
        }
        public void ShowMenu(Point p,Shortcut pin=null,Item item=Item.None)
        {
            ClosePanel();
            if(menu!=null)menu.Dispose();
            menu=BarMenuRenderer.CreateMenu();
            var root=menu.Items;
            if(pin!=null)
            {
                Add(root,SafeTitle(pin)).Enabled=false;
                PinCommands(root,pin,p);
                BarMenuRenderer.ShowHere(menu,p);
                return;
            }
            if(Windual.Available)Add(root,"Open Windual…",OpenFromTray);
            else Add(root,"Hardware Bar").Enabled=false;
            DesktopChoices(root,item);
            var data=Add(root,"Hardware").DropDownItems;
            ButtonMenu(data,ToolbarGroups.Hardware);
            data.Add(new ToolStripSeparator());
            var rate=Add(data,"Refresh interval").DropDownItems;
            foreach(int n in new[]{1,2,5})Add(rate,n+(n==1?" second":" seconds"),()=>Change(()=>Config.Seconds=n),Config.Seconds==n);
            var launch=Add(root,"Apps && tools").DropDownItems;
            AppShelfMenu(launch,p);
            LaunchMenu(launch,p);
            CameraProviders(Add(launch,"Screenshot tool").DropDownItems);
            CaptureKeyMenu(launch);
            var controls=Add(root,"Controls").DropDownItems;
            ButtonMenu(controls,ToolbarGroups.Controls);
            controls.Add(new ToolStripSeparator());
            Add(controls,"Show seconds",()=>Change(()=>{ Config.ShowSeconds=!Config.ShowSeconds;
                if(Config.ShowSeconds)Config.Hidden.Remove(Item.Date); }),Config.ShowSeconds);
            root.Add(new ToolStripSeparator());
            if(Windual.Available)Add(root,"Desktop widgets…",Windual.OpenWidgets);
            Add(root,"Appearance && effects…",()=>OpenAt(p,Item.Appearance));
            var monitors=Add(root,"Show on").DropDownItems;
            foreach(var s in Screen.AllScreens)
            {
                Screen source=s;
                Add(monitors,Host.DisplayName(s),()=>Change(()=>{Config.Target=Monitors.Id(source);Config.Both=false;},true),
                    !Config.Both && s.DeviceName==Config.Preferred().DeviceName);
            }
            Add(monitors,"All displays",()=>Change(()=>Config.Both=true,true),Config.Both);
            var pos=Add(root,"Position").DropDownItems;
            foreach(var edge in new[]{BarEdge.Top,BarEdge.Left,BarEdge.Right})
                Add(pos,edge==BarEdge.Top?"Top  ·  Full width":edge+"  ·  Full height",
                    ()=>Change(()=>{Config.FullWidth=true;Config.Edge=edge;}),Config.FullWidth && Config.Edge==edge);
            pos.Add(new ToolStripSeparator());
            var floating=Add(pos,"Floating").DropDownItems;
            foreach(string side in new[]{"Top left","Top center","Top right","Bottom left","Bottom center","Bottom right"})
            {
                double x=side.EndsWith("left")?0:side.EndsWith("right")?1:0.5, y=side.StartsWith("Top")?0:1;
                Add(floating,side,()=>Change(()=>{Config.FullWidth=false;Config.X=x;Config.Y=y;}),
                    !Config.FullWidth && Config.X==x && Config.Y==y);
            }
            if(Config.FullWidth && Config.Edge==BarEdge.Top)
            {
                var align=Add(root,"Top bar alignment").DropDownItems;
                foreach(var a in new[]{BarAlignment.Split,BarAlignment.Left,BarAlignment.Right})
                    Add(align,a==BarAlignment.Split?"Readings left, controls right":a.ToString(),()=>Change(()=>Config.Alignment=a),Config.Alignment==a);
            }
            var size=Add(root,"Size").DropDownItems;
            foreach(int pct in new[]{85,100,115,130})Add(size,pct+"%",()=>Change(()=>Config.Zoom=pct),Config.Zoom==pct);
            root.Add(new ToolStripSeparator());
            Add(root,"Close pinned panels",()=>ClosePanel(true)).Enabled=panels.Any(f=>f.Pinned);
            TaskbarMenu(root);
            Add(root,"Always on top",()=>Change(()=>Config.OnTop=!Config.OnTop),Config.OnTop);
            Add(root,"Hide over full-screen apps",()=>Change(()=>Config.HideFullscreen=!Config.HideFullscreen),Config.HideFullscreen);
            Add(root,"Start with Windows",()=>{
                try{Startup.Set(!Startup.Enabled);}
                catch(Exception ex){MessageBox.Show(ex.Message,"Windual");}
            },Startup.Enabled);
            Add(root,"Reset layout",()=>Change(()=>Config=new Settings(),true));
            root.Add(new ToolStripSeparator());
            Add(root,hidden?"Show toolbar":"Hide toolbar",Toggle);
            Add(root,Windual.Available?"Exit Windual":"Exit Hardware Bar",()=>dispatcher.BeginInvoke((Action)ExitWindual));
            BarMenuRenderer.ShowHere(menu,p);
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing && !disposed)
            {
                disposed=true;CloseFinder();
                ReleaseWindowsBar();
                stop.Set();pulse.Stop();pulse.Dispose();
                SystemEvents.DisplaySettingsChanged-=DisplayChanged;
                SystemEvents.UserPreferenceChanged-=PreferenceChanged;
                SystemEvents.PowerModeChanged-=PowerChanged;
                SystemEvents.SessionSwitch-=SessionChanged;
                foreach(var panel in panels.ToArray())panel.Dispose();
                if(desktopPlayer!=null)desktopPlayer.Dispose();
                if(desktopLink!=null)desktopLink.Dispose();
                if(hotkey!=null)hotkey.Dispose();
                Studio.Dispose();DisposeAlerts();feedback.Dispose();
                Features.Dispose();
                if(menu!=null)menu.Dispose();
                tray.Visible=false;tray.Dispose();
                foreach(var bar in bars)bar.Dispose();
                shelf.Dispose();
                foreach(var link in Pins)link.Icon=null;
                bars.Clear();
                dispatcher.Dispose();
                if(worker.Join(300)){stop.Dispose();samplingChange.Dispose();}
            }
            base.Dispose(disposing);
        }
    }
}
