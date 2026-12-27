using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace HardwareBar
{
    internal sealed partial class Controller
    {
        public List<Shortcut> Pins=new List<Shortcut>();
        bool inEditor;
        void LoadPins()
        {
            try {
                Pins=ShortcutStore.Read(ShortcutStore.FileName,Config);
            }
            catch(Exception ex) { MessageBox.Show(ex.Message,"Could not read shortcuts"); }
            RequestIcons();
        }
        void RequestIcons()
        {
            var pending=Pins.Where(s=>!s.Requested && !s.IsTool).ToArray();
            if(pending.Length==0)return;
            foreach(var s in pending)s.Requested=true;
            ThreadPool.QueueUserWorkItem(delegate {
                foreach(var entry in pending)
                {
                    var shortcut=entry;
                    var bitmap=ShortcutIcon.Load(shortcut.Target);
                    if(bitmap==null)continue;
                    try {
                        dispatcher.BeginInvoke((Action)delegate{
                            if(disposed || !Pins.Contains(shortcut)){bitmap.Dispose();return;}
                            shortcut.Icon=bitmap;
                            foreach(var bar in bars)bar.Invalidate();
                        });
                    } catch(InvalidOperationException){bitmap.Dispose();return;}
                }
            });
        }
        public Shortcut LinkFor(Item item)
        {
            int index=(int)item-(int)Item.FirstPin;
            return index>=0 && index<Pins.Count?Pins[index]:null;
        }
        public void OpenLink(Shortcut shortcut,Point anchor)
        {
            if(shortcut.IsTool)
            {
                OpenAt(anchor,shortcut.Tool);
                return;
            }
            try {Host.Run(QuickLink.Normalize(shortcut.Target));}
            catch(Exception ex) {MessageBox.Show(ex.Message+"\n\nRight-click the button to edit its target.","Windual");}
        }
        void UpdatePins(List<Shortcut> next)
        {
            try {ShortcutStore.Write(ShortcutStore.FileName,next);}
            catch(Exception ex) {MessageBox.Show(ex.Message,"Could not save shortcuts");return;}
            var old=Pins.ToArray();
            Pins.Clear();Pins.AddRange(next);
            foreach(var bar in bars)bar.Place();
            foreach(var panel in panels.ToArray())panel.RefreshPins();
            foreach(var pin in old)
                if(pin.Icon!=null && !next.Contains(pin))pin.Icon.Dispose();
            RequestIcons();
        }
        internal void ToggleTool(Item tool)
        {
            if(ToolPicker.Find(tool)==null)return;
            var next=new List<Shortcut>(Pins);
            bool add=next.RemoveAll(s=>s.Tool==tool)==0;
            if(add)next.Add(new Shortcut(tool));
            UpdatePins(next);
            if(Pins.Any(s=>s.Tool==tool)==add)Features.Feedback(add?FeedbackCue.Pin:FeedbackCue.Back);
        }
        public void EditLink(Shortcut pin,Point anchor)
        {
            if(inEditor)return;
            inEditor=true;
            dispatcher.BeginInvoke((Action)delegate {
                try {
                    using(var editor=new ShortcutDialog(pin==null?"":pin.Label,pin==null?"":pin.Target,anchor))
                    {
                        if(editor.ShowDialog()!=DialogResult.OK)return;
                        var next=new List<Shortcut>(Pins);
                        var entry=new Shortcut(editor.LabelText,editor.TargetText){After=pin==null?Item.None:pin.After};
                        if(next.Any(s=>s!=pin && QuickLink.SameTarget(s.Target,entry.Target)))
                        {
                            MessageBox.Show("This shortcut is already on your bar.","Shortcuts");
                            return;
                        }
                        if(pin==null)next.Add(entry);
                        else if(next.Contains(pin))next[next.IndexOf(pin)]=entry;
                        UpdatePins(next);
                    }
                } finally {inEditor=false;}
            });
        }
        public void PinFiles(string[] files)
        {
            try {
                var next=new List<Shortcut>(Pins);
                foreach(string file in files)
                {
                    string normalized=QuickLink.Normalize(file);
                    if(!next.Any(s=>QuickLink.SameTarget(s.Target,normalized)))
                        next.Add(new Shortcut(null,normalized));
                }
                if(next.Count!=Pins.Count) UpdatePins(next);
            }
            catch(Exception ex) {MessageBox.Show(ex.Message,"Could not pin this item");}
        }
        static string SafeTitle(Shortcut link)
        {
            string s=link.Label;
            if(s.Length>45)s=s.Substring(0,44)+"…";
            return s.Replace("&","&&");
        }
        void MoveLink(Shortcut pin,int direction)
        {
            var next=new List<Shortcut>(Pins);
            int index=next.IndexOf(pin), other=index+direction;
            if(index<0 || other<0 || other>=next.Count)return;
            next[index]=next[other];next[other]=pin;
            UpdatePins(next);
        }
        void PinCommands(ToolStripItemCollection parent,Shortcut pin,Point anchor)
        {
            int index=Pins.IndexOf(pin);
            Add(parent,"Open",()=>OpenLink(pin,anchor));
            if(pin.IsTool && pin.Tool==Item.Clips && Features.Clips.Enabled)
            {
                bool pause=!Features.Clips.Paused;
                Add(parent,pause?"Pause history for 10 minutes":"Resume clipboard history",()=>Features.SetClipPrivacy(pause));
            }
            if(pin.IsTool)DesktopChoices(parent,pin.Tool);
            if(!pin.IsTool)Add(parent,"Edit shortcut…",()=>EditLink(pin,anchor));
            var positions=Add(parent,"Position shortcut").DropDownItems;
            Add(positions,"Shortcuts",()=>PositionPin(pin,Item.None),pin.After==Item.None);
            foreach(var entry in Names)
            {
                var dest=entry.Key;
                if(Config.Hidden.Contains(dest))continue;
                Add(positions,"After "+entry.Value,()=>PositionPin(pin,dest),pin.After==dest);
            }
            Add(parent,"Move earlier",()=>MoveLink(pin,-1)).Enabled=index>0;
            Add(parent,"Move later",()=>MoveLink(pin,1)).Enabled=index>=0 && index<Pins.Count-1;
            Add(parent,"Unpin from bar",()=>UpdatePins(Pins.Where(s=>s!=pin).ToList()));
        }
        void PositionPin(Shortcut pin,Item after)
        {
            var next=new List<Shortcut>(Pins);
            int index=next.IndexOf(pin);
            if(index<0)return;
            var replacement=pin.IsTool?new Shortcut(pin.Tool):new Shortcut(pin.Label,pin.Target);
            replacement.After=after;next[index]=replacement;UpdatePins(next);
        }
        void LaunchMenu(ToolStripItemCollection parent,Point p)
        {
            Add(parent,"Manage shortcuts…",()=>OpenAt(p,Item.AddShortcut));
            parent.Add(new ToolStripSeparator());
            Add(parent,"Show screenshot button",()=>ToggleButton(Item.Screenshot),!Config.Hidden.Contains(Item.Screenshot));
            Add(parent,"Show + button",()=>ToggleButton(Item.AddShortcut),!Config.Hidden.Contains(Item.AddShortcut));
        }
        void ToggleButton(Item button)
        {
            Change(()=>{if(!Config.Hidden.Add(button))Config.Hidden.Remove(button);});
        }
        public void ShowMore(Point anchor,int start)
        {
            if(menu!=null)menu.Dispose();
            menu=BarMenuRenderer.CreateMenu();
            foreach(var entry in Pins.Skip(start))
            {
                var pin=entry;
                var row=Add(menu.Items,SafeTitle(pin));
                row.Click+=(sender,args)=>{if(Control.MouseButtons!=MouseButtons.Right)OpenLink(pin,anchor);};
                row.ToolTipText=pin.IsTool?pin.Label:pin.Target;
                row.MouseUp+=(sender,args)=>{
                    if(args.Button==MouseButtons.Right)dispatcher.BeginInvoke((Action)(()=>ShowMenu(anchor,pin)));
                };
            }
            menu.Items.Add(new ToolStripSeparator());
            Add(menu.Items,"Manage shortcuts…",()=>OpenAt(anchor,Item.AddShortcut));
            BarMenuRenderer.ShowHere(menu,anchor);
        }
    }
}
