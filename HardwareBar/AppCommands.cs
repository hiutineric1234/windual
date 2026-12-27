using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace HardwareBar
{
    internal sealed partial class Controller
    {
        internal static string WindowCount(int n){return n+" "+(n==1?"window":"windows");}
        void WindowChoice(ToolStripItemCollection items,AppWindow window)
        {
            string label=AppWindows.Caption(window);
            if(String.IsNullOrWhiteSpace(label))label=window.Label;
            Add(items,label+(window.Minimized?"   ·   Minimized":""),()=>LaterSwitch(window),window.Active);
        }
        void LaterSwitch(AppWindow window,bool minimize=false)
        {
            dispatcher.BeginInvoke((Action)delegate{
                if(disposed)return;
                if(minimize)AppWindows.Minimize(window);
                else AppWindows.Switch(window,false);
                scanStarted=0;
            });
        }
        void ActivateApp(Shortcut button,Point anchor)
        {
            var live=button.App.Windows.Where(AppWindows.Current).ToArray();
            if(live.Length==0)
            {
                scanStarted=0;
                // Stale temporary buttons must never start a replacement process.
                if(button.App.Pinned)LaunchShortcut(button);
                return;
            }
            if(live.Length==1)
            {
                AppWindows.Switch(live[0],true);
                scanStarted=0;return;
            }
            ChooseWindow(button,anchor,live);
        }
        bool AppCommands(ToolStripItemCollection items,Shortcut pin,Point point)
        {
            var live=pin.App.Windows.Where(AppWindows.Current).ToArray();
            if(live.Length>0)
            {
                if(live.Length>1)Add(items,WindowCount(live.Length)).Enabled=false;
                foreach(var entry in live)WindowChoice(items,entry);
                if(live.Length==1 && !live[0].Minimized)Add(items,"Minimize",()=>LaterSwitch(live[0],true));
                items.Add(new ToolStripSeparator());
            }
            if(pin.Target.Length>0 && (live.Length>0 || AppShelf.Temporary(pin)))
                Add(items,live.Length>0?"Launch again":"Open",()=>LaunchShortcut(pin));
            if(!AppShelf.Temporary(pin))return false;
            var active=Add(items,"Pin to bar",()=>PinFiles(new[]{pin.Target}));
            active.Enabled=pin.Target.Length>0 && ShortcutIcon.LocalProgram(pin.Target);
            if(!active.Enabled)active.ToolTipText="Pin the app’s shortcut using Tools.";
            if(pin.App.Origin==ShelfApp.Source.Frequent)
                Add(items,"Most used settings…",()=>Windual.OpenFrequent());
            return true;
        }
        void AppShelfMenu(ToolStripItemCollection items,Point anchor)
        {
            Add(items,"Group tools in one button",()=>Change(()=>Config.GroupTools=!Config.GroupTools),Config.GroupTools);
            Add(items,"Show open windows",()=>Change(()=>Config.RunningApps=!Config.RunningApps),Config.RunningApps);
            var suggest=Add(items,"Most used suggestions").DropDownItems;
            foreach(int n in new[]{0,1,2,3})
            {
                int count=n;
                Add(suggest,count==0?"Off":count==1?"1 app":count+" apps",
                    ()=>Change(()=>Config.Suggestions=count),Config.Suggestions==count);
            }
            suggest.Add(new ToolStripSeparator());
            Add(suggest,"Most used settings…",Windual.OpenFrequent);
            items.Add(new ToolStripSeparator());
            Add(items,"Pin an app or script…",()=>EditLink(null,anchor));
        }
    }
}
