using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace HardwareBar
{
    // Build the picker on a deliberate click. Window captions live only for
    // the lifetime of this transient flyout and never enter the usage history.
    internal sealed class AppPicker
    {
        internal sealed class Choice
        {
            internal Shortcut Link;
            internal string Title,Detail;
            internal bool Active;
            internal Action Open,Options;
        }
        internal string Title;
        internal readonly List<Choice> Rows=new List<Choice>();
    }
    internal sealed partial class Controller
    {
        void ChooseWindow(Shortcut button,Point anchor,AppWindow[] live)
        {
            var bar=bars.FirstOrDefault(b=>b.Target.DeviceName==Screen.FromPoint(anchor).DeviceName);
            if(bar==null)return;
            int index=Buttons.IndexOf(button);
            var host=index<0?Item.MoreShortcuts:(Item)((int)Item.FirstPin+index);
            if(!bar.HasButton(host))host=Item.MoreShortcuts;
            var menuData=new AppPicker{Title=button.Label};
            foreach(var win in live.OrderByDescending(w=>w.Active))
            {
                var w=win;
                string caption=AppWindows.Caption(w).Replace("&&","&");
                if(String.IsNullOrWhiteSpace(caption))caption=w.Label;
                var screen=Screen.FromHandle(w.Handle);
                string detail=(w.Minimized?"Minimized":w.Active?"Active":"Open")+"   ·   "+Host.DisplayName(screen);
                menuData.Rows.Add(new AppPicker.Choice{Link=button,Title=caption,Detail=detail,Active=w.Active,
                    Open=()=>LaterSwitch(w)});
            }
            OpenPanel(bar,Item.MoreShortcuts,bar.AnchorFor(host),menuData);
        }
        public void ShowMore(Toolbar bar,int start)
        {
            var chooser=new AppPicker{Title="More apps"};
            Point point=Cursor.Position;
            foreach(var entry in Buttons.Skip(start).OrderByDescending(s=>s.App!=null && s.App.Active))
            {
                var pin=entry;
                var app=pin.App;
                string note=pin.IsTool?"Tool":pin.Script?"Script":app==null?"Pinned":
                    app.Windows.Length>0?(app.Active?"Active   ·   ":app.Minimized?"Minimized   ·   ":"")+
                    WindowCount(app.Windows.Length):app.Origin==ShelfApp.Source.Frequent?"Most used this week":"Pinned";
                chooser.Rows.Add(new AppPicker.Choice{
                    Link=pin,Title=pin.Label,Detail=note,Active=app!=null && app.Active,
                    Open=()=>{if(Buttons.Contains(pin))OpenLink(pin,point);},
                    Options=()=>{if(Buttons.Contains(pin))ShowMenu(point,pin);}
                });
            }
            if(chooser.Rows.Count>0)OpenPanel(bar,Item.MoreShortcuts,bar.AnchorFor(Item.MoreShortcuts),chooser);
        }
    }
    internal sealed partial class Toolbar
    {
        internal bool HasButton(Item button){return layout.Cells.Exists(cell=>cell.Kind==button);}
    }
    internal sealed partial class Flyout
    {
        readonly AppPicker choices;
        int appFocus=-1;
        void TakeChoice(AppPicker.Choice row,bool options)
        {
            var action=options?row.Options:row.Open;
            if(action==null)return;
            Close();action();
        }
        bool ChooseKey(Keys key)
        {
            if(choices==null || choices.Rows.Count==0)return false;
            bool options=key==Keys.Apps || key==(Keys.Shift|Keys.F10);
            if((key==Keys.Enter || key==Keys.Space || options) && appFocus>=0)
            {
                TakeChoice(choices.Rows[appFocus],options);return true;
            }
            int n=choices.Rows.Count;
            if(key==Keys.Up || key==(Keys.Shift|Keys.Tab))appFocus=appFocus<=0?n-1:appFocus-1;
            else if(key==Keys.Down || key==Keys.Tab)appFocus=(appFocus+1)%n;
            else if(key==Keys.Home)appFocus=0;
            else if(key==Keys.End)appFocus=n-1;
            else return false;
            int start=appFocus*59,span=(int)(Height/scale)-top-9;
            if(start<offset)ScrollBy(start-offset);
            else if(start+55>offset+span)ScrollBy(start+55-offset-span);
            Invalidate();return true;
        }
        void PickerPage()
        {
            Header(choices==null?"Apps":choices.Title,"\uE737");
            if(choices==null)return;
            for(int j=0;j<choices.Rows.Count;j++)
            {
                int i=j;
                var row=choices.Rows[i];
                Block(54,(g,r,hot)=>{
                    bool selected=hot || appFocus==i;
                    Fill(g,r,12,selected?Bright:row.Active?Active:Card);
                    if(selected || row.Active)Border(g,r,12,Color.FromArgb(selected?120:73,Blue));
                    var state=g.Save();
                    g.TranslateTransform(r.X+27,r.Y+27);
                    if(row.Link.IsTool)
                        Symbol(g,ToolPicker.Find(row.Link.Tool).Icon,new Rectangle(-16,-16,32,32),21,Blue);
                    else Strip.AppIcon(g,row.Link,30);
                    g.Restore(state);
                    int width=r.Width-(row.Options!=null?92:65);
                    Label(g,row.Title,new Rectangle(r.X+53,r.Y+4,width,25),14,Ink);
                    DrawText(g,row.Detail,new Rectangle(r.X+53,r.Y+26,width,22),12.5f,
                        row.Active?Mint:Sub,StringAlignment.Near,"Segoe UI");
                    if(row.Options!=null)
                    {
                        var more=new Rectangle(r.Right-38,r.Y+11,32,32);
                        if(hot)Fill(g,more,9,Color.FromArgb(15,Ink));
                        Symbol(g,"\uE712",more,16,Blue);
                    }
                },p=>TakeChoice(row,row.Options!=null && p.X>Body-41));
                if(row.Options!=null)parts.Last().Options=p=>TakeChoice(row,true);
                parts.Last().Hint=row.Title+(row.Options==null?"":"   ·   … for options");
                y+=5;
            }
        }
    }
}
