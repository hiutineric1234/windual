using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using HardwareBar;
using Shortcut=HardwareBar.Shortcut;

internal static class ShelfTests
{
    static void Test(bool condition,string name)
    {
        if(!condition)throw new Exception(name);
        Console.WriteLine("PASS  "+name);
    }
    static AppWindow Window(string name,int i,bool active=false,bool minimized=false)
    {
        string path=@"C:\Demo\"+name+".exe";
        return new AppWindow{Identity=path,Program=path,Handle=new IntPtr(i),Pid=i+50,Active=active,Minimized=minimized,Label=name};
    }
    static void TestGroups()
    {
        string[] visits={"editor","studio","browser","test","weather","calculator","cmd"};
        var paths=visits.ToDictionary(item=>item,item=>@"C:\Demo\"+item+".exe",StringComparer.OrdinalIgnoreCase);
        var pins=ToolPicker.All.Select(t=>new Shortcut(t.Kind)).ToList();
        var editor=new Shortcut("Editor",@"C:\Demo\editor.lnk"){ProgramPath=paths["editor"]};
        var script=new Shortcut("Usage",@"C:\Demo\Usage Monitor.ps1");
        pins.Add(editor);pins.Add(script);
        var windows=new[]{Window("Editor",11),Window("Browser",12,true),Window("Browser",13),Window("Mail",14,false,true)};
        using(var shelf=new AppShelf())
        {
            var settings=new Settings{GroupTools=true,RunningApps=true,Suggestions=2};
            Test(shelf.Update(pins,settings,windows,visits,paths) && shelf.Items.Count==6 &&
                shelf.Items[0]==editor && shelf.Items[1]==script && shelf.Items[2].Label=="Mail" &&
                shelf.Items[3].Label=="Browser" && shelf.Items[4].Target==paths["studio"] &&
                shelf.Items[5].Target==paths["test"],"Pinned, open and suggested apps never repeat across sections");
            Test(editor.App.Pinned && editor.App.Windows.Length==1 && shelf.Items[2].App.Minimized &&
                shelf.Items[3].App.Active && shelf.Items[3].App.Windows.Length==2,
                "Pinned links merge with running windows and minimized apps remain reachable");
            Test(!shelf.Update(pins,settings,windows.Reverse().ToArray(),visits,paths),
                "Z-order changes never reshuffle running app buttons");
            var pin=shelf.Items[3];
            windows[1].Active=false;windows[3].Active=true;windows[3].Minimized=false;
            Test(shelf.Update(pins,settings,windows,visits,paths) && shelf.Items[3]==pin && !pin.App.Active &&
                shelf.Items[2].App.Active,"Focus changes update the active indicator in place");
            var more=windows.Concat(new[]{Window("New",25)}).ToList();
            shelf.Update(pins,settings,more,visits,paths);
            Test(shelf.Items[4].Label=="New" && shelf.Items[5].App.Origin==ShelfApp.Source.Frequent,
                "New windows arrive before suggestions");
            for(int n=0;n<=3;n++)
            {
                settings.Suggestions=n;
                shelf.Update(pins,settings,windows,visits,paths);
                Test(shelf.Items.Count(s=>AppShelf.Section(s)==2)==n,"Suggestion limit "+n);
            }
            shelf.Update(pins,settings,windows,new string[0],paths);
            Test(shelf.Items.Count==4,"Paused or disconnected Most used removes suggestions");
            settings.GroupTools=false;settings.RunningApps=false;
            shelf.Update(pins,settings,windows,new string[0],paths);
            Test(pins.SequenceEqual(shelf.Items),"Classic layout restores every original tool and shortcut");
            settings.GroupTools=true;settings.RunningApps=true;
            shelf.Update(pins,settings,new AppWindow[0],new string[0],paths);
            Test(shelf.Items.Count==2 && editor.App.Windows.Length==0,"Closing an app removes temporary icons and leaves its pin");
        }
        var start=QuickLink.Launch(script.Target);
        Test(script.Script && !start.UseShellExecute && start.Arguments=="-NoProfile -File \""+script.Target+"\"" &&
            start.WorkingDirectory==@"C:\Demo" && !QuickLink.IsScript("https://example.net/demo.ps1"),
            "PowerShell pins use a quoted file argument and the existing execution policy");
        Test(!AppWindows.Eligible("Shell_TrayWnd",0,false,true) && !AppWindows.Eligible("Widget",128,false,true) &&
            !AppWindows.Eligible("Owned",0,true,true) && AppWindows.Eligible("Main",0x40000,true,false) &&
            AppWindows.Eligible("CabinetWClass",0,false,true),"Shell, inactive tool windows and owned dialogs are excluded");
    }
    static void TestFeed()
    {
        var sample=new byte[]{2,6,0,101,100,105,116,111,114,9,0}.Concat(
            System.Text.Encoding.UTF8.GetBytes("瀏覽器")).ToArray();
        string input=Environment.GetEnvironmentVariable("WINDUAL_SUGGESTIONS_TEST_INPUT");
        if(!String.IsNullOrEmpty(input))
            Test(File.ReadAllBytes(input).SequenceEqual(sample),"Rust weekly suggestions match the Windows decoder");
        Test(DesktopLink.DecodeSuggestions(sample).SequenceEqual(new[]{"editor","瀏覽器"}) &&
            DesktopLink.DecodeSuggestions(new byte[]{0}).Length==0,"Bounded Unicode app list and opt-out packet");
        foreach(var bad in new[]{new byte[]{1,1,0,47},new byte[]{1,1,0,58},new byte[]{1,1,0,92},new byte[]{0,33},
            new byte[]{17},new byte[]{1,1,0,255},new byte[]{1,9,0,1},new byte[]{1,0,0}})
            if(DesktopLink.DecodeSuggestions(bad)!=null)throw new Exception("Untrusted suggestion packet");
        Test(true,"Invalid app names, paths, malformed data and trailing bytes rejected");
    }
    // No Win32 calls. Keep the test process independent of the user's shell.
    sealed class SimulatedTray : WindowsTaskbar
    {
        internal bool[] Windows=new[]{true,true,false};
        internal SimulatedTray(){shell=1;}
        internal void NewShell(){shell++;}
        internal override IEnumerable<IntPtr> Find()
        {
            for(int i=0;i<Windows.Length;i++)yield return new IntPtr(i+1);
        }
        protected override bool Visible(IntPtr w){return Windows[w.ToInt32()-1];}
        protected override bool SetVisible(IntPtr w,bool show){Windows[w.ToInt32()-1]=show;return true;}
    }
    static void TestRecovery()
    {
        var tray=new SimulatedTray();
        var backup=new SimulatedTray{Windows=tray.Windows};
        backup.RememberHidden();
        Test(tray.Maintain() && tray.Count==2 && !tray.Windows.Any(v=>v),"Only visible Explorer taskbars are hidden");
        tray.Windows[1]=true;
        Test(tray.Maintain() && !tray.Windows.Any(v=>v),"Returning secondary taskbar follows the active session");
        tray.Release();
        Test(tray.Windows.SequenceEqual(new[]{true,true,false}),"Exit restores both displays and preserves earlier hidden state");
        tray.Maintain();backup.Release(true);
        Test(tray.Windows.SequenceEqual(new[]{true,true,false}),"Emergency recovery respects a previously hidden taskbar");
        tray.Maintain();tray.NewShell();tray.Release();
        Test(!tray.Windows.Any(v=>v),"Stale window handles cannot affect a new Explorer process");
        var unavailable=new SimulatedTray{Windows=new bool[0]};
        for(int i=0;i<47;i++)if(!unavailable.Maintain())throw new Exception("Explorer restart grace period");
        Test(!unavailable.Maintain(),"An unavailable Explorer ends taskbar replacement");
        var refused=new SimulatedTray();
        refused.Maintain();
        for(int i=0;i<11;i++){refused.Windows[0]=true;refused.Maintain();}
        refused.Windows[0]=true;
        Test(!refused.Maintain(),"A taskbar that resists hiding ends the session");
    }
    static void TestLayout(string output)
    {
        var cfg=new Settings{GroupTools=true,Suggestions=3,HideWindowsBar=true};
        var stored=Settings.ParseLines(cfg.ToLines());
        var old=Settings.ParseLines(cfg.ToLines().Take(39).ToArray());
        Test(stored.Suggestions==3 && stored.HideWindowsBar && stored.GroupTools && stored.RunningApps &&
            !old.HideWindowsBar && old.GroupTools && old.Suggestions==2,"Taskbar replacement needs explicit opt-in and survives restart");
        var list=new List<Shortcut>();
        for(int i=0;i<35;i++)
        {
            var win=Window("App"+i,i+100,i==10);
            var pin=new Shortcut("App "+i,win.Program);
            pin.App=new ShelfApp(i<4?ShelfApp.Source.Pinned:i<32?ShelfApp.Source.Open:ShelfApp.Source.Frequent,
                win.Program,new[]{win});
            list.Add(pin);
        }
        var sample=new Reading{Cpu=19,Gpu=43,Ram=11,Total=32,Heat=51};
        foreach(var edge in new[]{BarEdge.Left,BarEdge.Right,BarEdge.Top})
        foreach(int length in new[]{490,720,768,900,1024,1080,1440,1694,2560,3840})
        foreach(int count in new[]{0,1,3,5,8,35})
        foreach(var align in new[]{BarAlignment.Left,BarAlignment.Right,BarAlignment.Split})
        {
            var apps=list.Take(count).ToList();
            var bar=new Strip(cfg.Hidden,true,edge,length,align,apps,true);
            var cells=bar.Cells.OrderBy(c=>bar.Vertical?c.Y:c.X);
            int end=0;
            foreach(var cell in cells)
            {
                if((bar.Vertical?cell.Y:cell.X)<end || cell.X+cell.W>bar.Width ||
                    cell.Y+cell.H>bar.LogicalHeight ||
                    bar.Hit(cell.X+cell.W/2f,cell.Y+cell.H/2f)!=cell.Kind)
                    throw new Exception("Grouped icon collision "+cell.Kind+" "+length);
                end=bar.Vertical?cell.Y+cell.H:cell.X+cell.W;
            }
            var overflow=apps.Skip(bar.VisiblePins).FirstOrDefault(s=>s.App.Active);
            if(bar.ActiveOverflow!=overflow)throw new Exception("Active app was lost in overflow");
            if(cells.Count(c=>c.Kind==Item.Tray)!=1 || cells.Count(c=>c.Kind==Item.Tools)!=1 ||
                cells.Count(c=>c.Kind==Item.Search)!=1 || cells.Any(c=>c.Kind==Item.Screenshot || c.Kind==Item.AddShortcut) ||
                cells.Any(c=>c.Kind==Item.MoreShortcuts)!=(bar.VisiblePins<count))throw new Exception("Grouped overflow lost");
        }
        Test(true,"540 grouped layouts cover small screens, all three edges, alignment and overflow");
        var shortList=list.Take(4).ToList();
        var a=new Strip(cfg.Hidden,true,BarEdge.Right,1694,BarAlignment.Split,shortList,true);
        var b=new Strip(cfg.Hidden,true,BarEdge.Right,1694,BarAlignment.Split,list.Take(8).ToList(),true);
        Test(b.StartFrom(a) && Strip.Ease(0)==0 && Strip.Ease(.11)>.5 && Strip.Ease(.235)==1,
            "New app transitions settle without an idle animation");
        Test(Strip.TapLift(0)==0 && Math.Abs(Strip.TapLift(1f/3)-1)<.001f &&
            Strip.TapLift(.75f)<.4f && Strip.TapLift(1)==0 && Strip.TapLift(2)==0,
            "App click rises once and settles exactly without drift");
        var before=a.Cells.First(c=>c.Kind==Item.Tools);
        var after=b.Cells.First(c=>c.Kind==Item.Tools);
        Test(b.Hit(before.X+48,before.Y+24,0)==Item.Tools && b.Hit(after.X+48,after.Y+24,1)==Item.Tools,
            "Click targets follow the moving Tools icon");
        using(var screen=new Bitmap(82,1440))
        using(var g=Graphics.FromImage(screen)){
            b.Draw(g,sample,.85f,Item.Tools);
            screen.Save(Path.Combine(output,"Shelf85.png"),ImageFormat.Png);
        }
    }
    internal static void Run(string output)
    {
        TestGroups();TestFeed();TestRecovery();TestLayout(output);
        Flyout.CheckTools(output);
    }
}

namespace HardwareBar
{
    internal sealed partial class Flyout
    {
        internal static void CheckTools(string output)
        {
            var cfg=new Settings{HideWindowsBar=true,Glass=true};
            var old=Theme.Current;Theme.Current=cfg;
            try{
                foreach(float scale in new[]{1f,1.5f,2f})
                using(var features=new BarTools(cfg))
                {
                    var work=new Rectangle(-1024,-1440,2478,1440);
                    var bar=new Rectangle(work.Right,work.Y,82,1440);
                    var anchor=new PanelAnchor(bar,new Rectangle(work.Right,-925,82,48),BarEdge.Right,work,scale);
                    using(var panel=new Flyout(anchor,Item.Tools,()=>new Reading(),true,new List<Shortcut>(),IntPtr.Zero,features))
                    {
                        if(panel.title!="Tools" || !work.Contains(panel.Bounds) || panel.maxScroll!=0)throw new Exception("Tools location");
                        var cells=panel.parts.Where(p=>!p.Fixed && p.Rect.Width==102).ToList();
                        if(cells.Count!=6 || GridTools.Distinct().Count()!=6)throw new Exception("Grouped tools");
                        foreach(var cell in cells)
                            if(panel.Hit(new Point(cell.Rect.X+2,cell.Rect.Y+2))!=cell)throw new Exception("Tool hit");
                        panel.Picture(Path.Combine(output,"Tools"+(int)(scale*100)));
                        Item option=Item.None;
                        panel.OpenToolOptions=(tool,point)=>option=tool;
                        for(int n=0;n<cells.Count;n++){
                            var r=cells[n].Rect;
                            panel.OnMouseUp(new MouseEventArgs(MouseButtons.Right,1,panel.Px(r.X+6),panel.Px(r.Y+7),0));
                            if(option!=GridTools[n] || panel.page!=Item.Tools)throw new Exception("Tool context options");
                        }
                        if(!panel.ToolKey(Keys.Right) || !panel.ToolKey(Keys.Shift|Keys.F10) || option!=Item.Screenshot)
                            throw new Exception("Camera keyboard options");
                        bool clicked=false;
                        panel.OpenCapture=()=>clicked=true;
                        panel.ClickPart(cells[0].Rect.X+5,cells[0].Rect.Y+7);
                        if(!clicked)throw new Exception("Capture action");
                        panel.ClickPart(cells[5].Rect.X+5,cells[5].Rect.Y+7);
                        if(panel.page!=Item.Calculator || !work.Contains(panel.Bounds))throw new Exception("Calculator link");
                        panel.ClickBack();
                        if(panel.page!=Item.Tools || !panel.ToolKey(Keys.Right) || !panel.ToolKey(Keys.Down) ||
                            !panel.ToolKey(Keys.Left) || !panel.ToolKey(Keys.Enter) || panel.page!=Item.Clips)
                            throw new Exception("Tool keyboard navigation");
                        if(panel.history.Count!=1 || panel.history.Peek()!=Item.Tools)throw new Exception("Tools back link");
                        panel.SourceItem=Item.Tools;panel.TogglePin();
                        if(!panel.Pinned || panel.SourceItem!=Item.Clips || panel.history.Count!=0)
                            throw new Exception("Pinned tool must leave the grid free");
                    }
                }
                Console.WriteLine("PASS  Tools grid, capture, calculator, independent pins, keyboard, back, 100–200% scaling and stacked monitors");
                Console.WriteLine("PASS  Right-click options for all six tiles and keyboard access preserve the grid");
                var small=new Rectangle(-854,-768,854,768);
                var spot=new PanelAnchor(new Rectangle(0,-768,82,768),new Rectangle(0,-410,82,45),BarEdge.Right,small,1);
                var choices=new AppPicker{Title="More apps"};
                int choice=-1;
                for(int i=0;i<28;i++)
                {
                    int id=i;
                    var link=new Shortcut("Sample "+i,@"C:\Example\"+i+".exe");
                    choices.Rows.Add(new AppPicker.Choice{Title=link.Label,Detail=i>2?"Pinned":"2 windows",
                        Link=link,Active=i==2,Open=()=>choice=id,Options=()=>choice=99});
                }
                using(var data=new BarTools(cfg))
                using(var panel=new Flyout(spot,Item.MoreShortcuts,()=>new Reading(),true,new List<Shortcut>(),IntPtr.Zero,data,choices))
                {
                    if(!small.Contains(panel.Bounds) || panel.maxScroll<=0)throw new Exception("Window list size");
                    panel.ChooseKey(Keys.End);
                    if(panel.offset==0 || panel.appFocus!=27)throw new Exception("Window picker scrolling");
                    panel.ChooseKey(Keys.Enter);
                    if(choice!=27)throw new Exception("Window picker item dispatch");
                }
                using(var data=new BarTools(cfg))
                using(var panel=new Flyout(spot,Item.MoreShortcuts,()=>new Reading(),true,new List<Shortcut>(),IntPtr.Zero,data,choices))
                {
                    panel.ClickPart(321,75);
                    if(choice!=99)throw new Exception("Options must not launch an app");
                }
                using(var data=new BarTools(cfg))
                using(var panel=new Flyout(spot,Item.MoreShortcuts,()=>new Reading(),true,new List<Shortcut>(),IntPtr.Zero,data,choices))
                {
                    choice=-1;panel.OnMouseUp(new MouseEventArgs(MouseButtons.Right,1,78,75,0));
                    if(choice!=99)throw new Exception("Right-click options must not switch windows");
                }
                Console.WriteLine("PASS  App overflow stays on the current display and reaches all 28 items without launching from Options");
            }finally{Theme.Current=old;}
        }
    }
}
