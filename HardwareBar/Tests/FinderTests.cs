using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace HardwareBar
{
    internal static class FinderTests
    {
        static void Test(bool ok,string what)
        {
            if(!ok)throw new Exception(what);
            Console.WriteLine("PASS  "+what);
        }
        static FoundApp Program(string name,string file)
        {
            var path=@"C:\Demo\"+file+".exe";
            return new FoundApp(name,path,path);
        }
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr window,int message,IntPtr w,IntPtr l);
        static void Placement()
        {
            foreach(var edge in new[]{BarEdge.Left,BarEdge.Right,BarEdge.Top})
            foreach(var dpi in new[]{1f,1.25f,1.5f,2f})
            {
                var hidden=new Settings().Hidden;
                var strip=new Strip(hidden,true,edge,1500,BarAlignment.Split,new Shortcut[0],true);
                var tools=strip.Cells.Single(c=>c.Kind==Item.Tools);
                var find=strip.Cells.Single(c=>c.Kind==Item.Search);
                if(strip.Hit(find.X+find.W/2,find.Y+find.H/2)!=Item.Search ||
                   (strip.Vertical?tools.Y+tools.H!=find.Y:tools.X+tools.W!=find.X))
                    throw new Exception("Search must follow Tools");
                hidden.Add(Item.Search);
                var compact=new Strip(hidden,true,edge,1500,BarAlignment.Split,new Shortcut[0],true);
                if(compact.Cells.Any(c=>c.Kind==Item.Search))throw new Exception("Search visibility");
                var work=new Rectangle(-780,-1440,2478,1440);
                var bar=strip.Vertical?new Rectangle(edge==BarEdge.Right?work.Right:work.Left-82,work.Y,82,1440):
                    new Rectangle(work.Left,work.Y-52,2478,52);
                var anchor=new PanelAnchor(bar,bar,edge,work,dpi);
                var target=anchor.Fit((int)(356*dpi),(int)(320*dpi));
                var origin=anchor.ToolOrigin(target);
                int prev=int.MaxValue;
                for(int t=0;t<=190;t++)
                {
                    var p=Flyout.ToolPosition(origin,target.Location,t);
                    var bounds=new Rectangle(p,target.Size);
                    int dist=Math.Abs(p.X-target.X)+Math.Abs(p.Y-target.Y);
                    if(!work.Contains(bounds) || bar.IntersectsWith(bounds) || dist>prev ||
                        (t==0 && p!=origin) || (t>=155 && p!=target.Location) ||
                        (strip.Vertical?p.Y!=target.Y:p.X!=target.X))
                        throw new Exception("Tool entrance must be monotone, anchored and within its own screen");
                    prev=dist;
                }
            }
            Test(!Flyout.GridTools.Contains(Item.Search) && Flyout.GridTools.Contains(Item.AddShortcut),
                "One direct Search button with no duplicate tile, and Pin app remains in Tools");
            Test(true,"Toolbox follows all three bar edges without overshoot at 100, 125, 150 and 200 percent");
        }
        internal static void Run()
        {
            Placement();
            string[] order={"editor","chrome","unknown","notepad","editor"};
            var known=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            var pins=new[]{new Shortcut("Chrome",@"C:\Demo\chrome.exe"),new Shortcut(Item.Clips),
                new Shortcut("Budget",@"C:\Demo\budget.ps1"),new Shortcut("Docs","https://example.org")};
            var installed=new[]{Program("Google Chrome","chrome"),Program("File Explorer","explorer"),
                Program("Café Editor","editor"),Program("Visual Studio Code","code"),
                new FoundApp("Notepad",null,null,false,"Microsoft.WindowsNotepad_8wekyb3d8bbwe!App"),
                Program("備忘錄","memo"),Program("Calculator","calc")};
            var browser=new AppWindow{Label="Chrome",Program=pins[0].Target,Minimized=true,Pid=22};
            var live=new[]{browser};
            var cat=new FinderCatalog(pins,installed,live,known,order);
            Test(cat.Results("chrome",order).Single().Window==browser &&
                cat.Frequent("CHROME").Detail=="Restore" && !installed[0].Running,
                "Pinned, installed and minimized versions of one app share a single search result");
            Test(cat.Top(order,6).Select(a=>a.Stem).SequenceEqual(new[]{"editor","chrome","notepad"}) &&
                cat.Frequent("budget")==null && cat.Frequent("docs")==null && cat.Frequent("cmd")==null &&
                !cat.Results("Clipboard",order).Any(),
                "Most used keeps visit order and never turns a tool, website or script label into a quick launch");
            Test(cat.Results("cafe",order).First().Title=="Café Editor" &&
                cat.Results("  ＶＳＣ ",order).First().Stem=="code" &&
                cat.Results("code studio",order).First().Stem=="code" &&
                cat.Results("檔案總管",order).Single().Stem=="explorer" &&
                cat.Results("記事本",order).Single().Stem=="notepad" &&
                cat.Results("小算盤",order).Single().Stem=="calc" &&
                cat.Results("備忘",order).Single().Stem=="memo" && !cat.Results("   ",order).Any(),
                "Chinese, full-width text, accents, initials and multi-word queries work");
            Test(ShellApps.ValidId(installed[4].Package) && !ShellApps.ValidId("bad/thing_a!App") &&
                !ShellApps.ValidId("Foo_abc!App -arg") && !ShellApps.ValidId(@"C:\bad.exe") &&
                !ShellApps.ValidId("Foo_abc!App\n") && !ShellApps.ValidId(""),
                "Packaged applications require an enumerated, valid Windows app ID");
            var second=new FoundApp("Editor",@"D:\Editor.lnk",@"D:\Editor.exe");
            var ambiguous=new FinderCatalog(pins,installed.Concat(new[]{second}),live,known,order);
            Test(ambiguous.Frequent("editor")==null && ambiguous.Results("editor",order).Count==2,
                "Different paths sharing one executable name require an explicit choice");
            var area=new Rectangle(-780,-1440,2478,1440);
            // Instantiate the native edit and paint the form without ever
            // showing a window or sending a keystroke to the active desktop.
            using(var popup=new AppFinder(null,area,1.5f,pins,installed,live,known,order,false))
            using(var b=new Bitmap(popup.Width,popup.Height))
            {
                var edit=popup.Query;
                var handle=edit.Handle;
                popup.DrawToBitmap(b,popup.ClientRectangle);
                Test(edit.HintVisible && edit.TextLength==0 && edit.BorderStyle==BorderStyle.None,
                    "The native search box renders an empty, borderless prompt");
                SendMessage(handle,0x10d,IntPtr.Zero,IntPtr.Zero);
                Test(edit.Composing && !edit.HintVisible && !popup.HandleKey(Keys.Enter) &&
                    !popup.HandleKey(Keys.Down) && !popup.HandleKey(Keys.Escape),
                    "An active IME owns Enter, arrows and Escape");
                SendMessage(handle,0x10e,IntPtr.Zero,IntPtr.Zero);
                edit.Text="記事本";
                Test(!edit.Composing && popup.SelectedTitle=="Notepad" && !edit.HintVisible,
                    "Completing composition updates results");
            }
            foreach(var screen in new[]{area,new Rectangle(0,0,3840,2130),new Rectangle(-720,80,640,404)})
            foreach(float dpi in new[]{1f,1.25f,1.5f,2f})
            using(var popup=new AppFinder(null,screen,dpi,pins,installed,live,known,order,false))
            {
                Point start=popup.Location;
                if(popup.Section!="Most used" || popup.SelectedTitle!="Café Editor" ||
                   !screen.Contains(popup.Bounds) || Math.Abs(popup.Left*2+popup.Width-(screen.Left*2+screen.Width))>1)
                    throw new Exception("Most used and centering");
                popup.HandleKey(Keys.Right);
                if(popup.SelectedTitle!="Chrome")throw new Exception("Grid movement");
                popup.Query.Text="e";
                popup.HandleKey(Keys.Down);
                if(popup.Highlight!=1 || popup.Location!=start || !screen.Contains(popup.Bounds))
                    throw new Exception("Search anchor or keyboard navigation");
                popup.HandleKey(Keys.Up);
                if(popup.Highlight!=0 || popup.HandleKey(Keys.Right))throw new Exception("Text caret");
                popup.Query.Text="qnotarealapplication";
                if(popup.ResultCount!=0 || popup.Location!=start || !screen.Contains(popup.Bounds))
                    throw new Exception("No results");
                popup.Query.Clear();
                if(popup.Location!=start || popup.Section!="Most used")throw new Exception("Clear");
            }
            Test(true,"Typing only moves the bottom edge on stacked, narrow and high-DPI monitors");
            string opened=null;
            using(var popup=new AppFinder(null,area,1f,pins,null,live,known,order,false))
            {
                popup.Launch=a=>{opened=a.Title;return false;};
                popup.Query.Text="記事本";
                popup.HandleKey(Keys.Enter);
                if(opened!=null)throw new Exception("Started before indexing");
                popup.SetCatalog(installed,live);
                Test(opened==null,"An unfocused search window cannot launch a pending match");
                popup.HandleKey(Keys.Enter);
                Test(opened=="Notepad" && popup.Query.Text=="記事本" && !popup.IsDisposed,
                    "A failed launch keeps the original search");
            }
            opened=null;
            using(var popup=new AppFinder(null,area,1f,pins,null,live,known,order,false))
            {
                popup.Launch=a=>{opened=a.Title;return false;};
                popup.Query.Text="記事本";popup.HandleKey(Keys.Enter);popup.Query.Text="小算盤";
                popup.SetCatalog(installed,live);
                Test(opened==null && popup.SelectedTitle=="Calculator","Changing a pending query cancels the early Enter");
            }
            using(var popup=new AppFinder(null,area,1f,pins,installed,live,known,order,false))
            {
                popup.Launch=a=>{opened=a.Title;return false;};
                popup.PressTestRow(0,true);popup.SetFrequent(new[]{"chrome","editor"});
                popup.PressTestRow(0,false);
                Test(opened==null,"A changed ranking between mouse down and up cannot launch a different app");
                popup.PressTestRow(0,true);popup.PressTestRow(0,false);
                Test(opened=="Chrome","A single Most used click opens the chosen app");
            }
        }
    }
    internal sealed partial class AppFinder
    {
        internal void PressTestRow(int row,bool down)
        {
            var r=ItemBox(row);
            var click=new MouseEventArgs(MouseButtons.Left,1,r.X+r.Width/2,r.Y+r.Height/2,0);
            if(down)OnMouseDown(click);else OnMouseUp(click);
        }
    }
}
