using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace HardwareBar
{
    // An ordinary focused edit control. No keyboard hook, simulated Win key,
    // global hotkey, clipboard access or persistent query history.
    internal sealed class FinderInput : TextBox
    {
        internal bool Composing {get;private set;}
        internal bool HintVisible {get{return TextLength==0 && !Composing;}}
        void PaintHint(Graphics g)
        {
            TextRenderer.DrawText(g,"Search apps",Font,new Rectangle(4,0,Math.Max(0,Width-4),Height),
                Theme.Mix(BackColor,ForeColor,.66f),TextFormatFlags.Left|TextFormatFlags.VerticalCenter|
                TextFormatFlags.NoPadding|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix);
        }
        protected override void WndProc(ref Message m)
        {
            if(m.Msg==0x10D)Composing=true;  // WM_IME_STARTCOMPOSITION
            if(m.Msg==0x10E)Composing=false;
            base.WndProc(ref m);
            if(m.Msg==0x10D || m.Msg==0x10E)Invalidate();
            // Reading TextLength sends WM_GETTEXTLENGTH to this very edit.
            // Only check the hint during paint, never for every message.
            if((m.Msg==0xF || m.Msg==0x318) && IsHandleCreated && HintVisible)
            {
                if(m.Msg==0xF)using(var g=CreateGraphics())PaintHint(g);
                else if(m.Msg==0x318 && m.WParam!=IntPtr.Zero)using(var g=Graphics.FromHdc(m.WParam))PaintHint(g);
            }
        }
    }

    internal sealed partial class AppFinder : Form
    {
        internal readonly Toolbar Source;
        internal readonly FinderInput Query;
        readonly Rectangle work;
        readonly float dpi;
        readonly bool loadIcons;
        readonly Font inputFont;
        readonly Color ink=Color.FromArgb(244,248,255),muted=Color.FromArgb(177,194,218);
        readonly Color top=Theme.Mix(Theme.Surface,Theme.Raised,.77f);
        readonly Color body=Theme.Mix(Theme.Surface,Theme.Raised,.38f);
        readonly List<Shortcut> pins;
        readonly IDictionary<string,string> known;
        FoundApp[] installed;
        AppWindow[] windows;
        FinderCatalog catalog;
        string[] frequent;
        List<FoundApp> results=new List<FoundApp>();
        int selected,first,columns,limit;
        string section,problem;
        bool waiting,opening,chosen;
        volatile bool dead;
        string pressedKey;
        Point lastMouse;
        bool Grid {get{return String.IsNullOrWhiteSpace(Query.Text);}}
        int Px(float value){return (int)Math.Round(value*dpi);}
        int Header {get{return Px(74);}}
        int StartY {get{return Header+Px(42);}}
        int RowHeight {get{return Px(53);}}
        int PageSize {get{return Math.Min(results.Count,Grid?columns:limit);}}
        int PaddingX {get{return Px(13);}}
        Rectangle ClearBounds {get{return new Rectangle(Width-Px(69),Px(19),Px(50),Px(36));}}
        internal string SelectedTitle {get{return selected>=0 && selected<results.Count?results[selected].Title:null;}}
        internal int ResultCount {get{return results.Count;}}
        internal string Section {get{return section;}}
        internal int Highlight {get{return selected;}}

        internal AppFinder(Toolbar source,Rectangle area,float scale,IEnumerable<Shortcut> pinned,
            FoundApp[] apps,IEnumerable<AppWindow> live,IDictionary<string,string> programs,string[] suggestions,
            bool icons=true)
        {
            Source=source;work=area;
            dpi=Math.Max(.4f,Math.Min(scale,Math.Min(area.Width/370f,area.Height/260f)));
            pins=pinned.Where(p=>!p.IsTool).ToList();known=programs;
            frequent=suggestions;windows=live.ToArray();installed=apps;
            loadIcons=icons;
            Text="Windual Search";AccessibleName="Search apps";
            FormBorderStyle=FormBorderStyle.None;
            AutoScaleMode=AutoScaleMode.None;StartPosition=FormStartPosition.Manual;
            ShowInTaskbar=false;TopMost=true;DoubleBuffered=true;KeyPreview=true;
            BackColor=body;
            Width=Math.Max(1,Math.Min(Px(642),area.Width-Px(36)));
            columns=Math.Max(2,Math.Min(6,(Width-PaddingX*2)/Px(96)));
            limit=Math.Max(1,Math.Min(6,(area.Height-StartY-Px(60))/RowHeight));
            inputFont=new Font("Segoe UI",26*dpi,FontStyle.Regular,GraphicsUnit.Pixel);
            Query=new FinderInput{BorderStyle=BorderStyle.None,Font=inputFont,MaxLength=160,BackColor=top,
                ForeColor=ink,AccessibleName="Search apps",ShortcutsEnabled=true,TabIndex=0};
            Query.SetBounds(Px(65),(Header-Query.PreferredHeight)/2,Width-Px(143),Query.PreferredHeight);
            Controls.Add(Query);
            Query.TextChanged+=delegate{problem=null;waiting=false;chosen=false;pressedKey=null;Filter(false);Query.Invalidate();};
            lastMouse=Cursor.Position;
            Reindex(false);
        }
        protected override CreateParams CreateParams {
            get{var p=base.CreateParams;p.ExStyle|=0x80;p.ClassStyle|=0x20000;return p;}
        }
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if(dead)return;
            Activate();Query.Focus();ScheduleIcons();
        }
        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if(!dead && Visible && !opening && !IsDisposed && !Disposing)Close();
        }
        internal void SetFrequent(string[] names)
        {
            if(dead || names.SequenceEqual(frequent))return;
            frequent=names;
            Reindex(true);
        }
        internal void SetCatalog(FoundApp[] apps,AppWindow[] live)
        {
            if(dead)return;
            installed=apps;windows=live;Reindex(chosen);
            if(waiting && installed!=null)
            {
                waiting=false;
                if(!Grid && results.Count!=0 && !Query.Composing && ContainsFocus)OpenSelected();
            }
        }
        void Reindex(bool keepSelection)
        {
            catalog=new FinderCatalog(pins,installed??new FoundApp[0],windows,known,frequent);
            Filter(keepSelection);
        }
        void Filter(bool keepSelection)
        {
            string key=keepSelection && selected<results.Count?results[selected].Key:null;
            if(Grid)
            {
                results=catalog.Top(frequent,columns);
                section="Most used";
                if(results.Count==0)
                {
                    section="Quick access";
                    results=catalog.Items.Where(a=>a.Pinned || a.Running)
                        .OrderByDescending(a=>a.Pinned).Take(columns).ToList();
                }
            }
            else
            {
                results=catalog.Results(Query.Text,frequent);
                section=results.Count==1?"1 result":results.Count.ToString(CultureInfo.InvariantCulture)+" results";
            }
            if(results.Count==0)section=installed==null?"Searching…":Grid?"Search by app name":"No matching apps";
            selected=key==null?0:Math.Max(0,results.FindIndex(a=>a.Key==key));
            first=Math.Max(0,selected-PageSize+1);
            FitWindow();
            Query.AccessibleDescription=SelectedTitle??section;
            ScheduleIcons();Invalidate();
        }
        void FitWindow()
        {
            int h=results.Count==0?Header+Px(50):StartY+(Grid?Px(101):RowHeight*PageSize)+Px(13);
            // Reserve room for the longest list before typing. Only the
            // bottom edge moves when switching from suggestions to results.
            int full=StartY+Math.Max(Px(101),RowHeight*limit)+Px(13);
            int topY=work.Y+Math.Max(0,Math.Min((int)(work.Height*.265),work.Height-full-Px(13)));
            var next=new Rectangle(work.Left+(work.Width-Width)/2,topY,Width,h);
            bool resize=Size!=next.Size;
            if(Bounds!=next)Bounds=next;
            if(resize || Region==null)
            {
                using(var path=Strip.Round(0,0,Width,Height,Px(Theme.Current.Rounded?20:3)))
                    Region=new Region(path);
            }
        }
        internal Rectangle ItemBox(int row)
        {
            int inner=Width-2*PaddingX;
            if(!Grid)return new Rectangle(PaddingX,StartY+row*RowHeight,inner,RowHeight-Px(2));
            int left=inner*row/columns,right=inner*(row+1)/columns;
            return new Rectangle(PaddingX+left+Px(2),StartY,right-left-Px(4),Px(101));
        }
        int IndexAt(Point pt)
        {
            for(int i=0;i<PageSize;i++)if(ItemBox(i).Contains(pt))return first+i;
            return -1;
        }
        void SelectIndex(int index)
        {
            if(index<0 || index>=results.Count)return;
            chosen=true;
            if(index==selected)return;
            selected=index;problem=null;waiting=false;
            int old=first;
            if(index<first)first=index;
            if(index>=first+PageSize)first=index-PageSize+1;
            if(first!=old)ScheduleIcons();
            Query.AccessibleDescription=SelectedTitle;
            Invalidate();
        }
        internal bool HandleKey(Keys key)
        {
            if(Query.Composing)return false;
            if(key==Keys.Escape){Close();return true;}
            if(key==Keys.Enter){OpenSelected();return true;}
            if(key==Keys.Down || key==Keys.Tab || (Grid && key==Keys.Right)){
                if(results.Count>0)SelectIndex((selected+1)%results.Count);
                return true;
            }
            if(key==Keys.Up || key==(Keys.Shift|Keys.Tab) || (Grid && key==Keys.Left)){
                if(results.Count>0)SelectIndex((selected+results.Count-1)%results.Count);
                return true;
            }
            if(key==Keys.PageDown || key==Keys.PageUp){
                SelectIndex(Math.Max(0,Math.Min(results.Count-1,selected+(key==Keys.PageDown?PageSize:-PageSize))));
                return true;
            }
            return false;
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys key)
        {return HandleKey(key) || base.ProcessCmdKey(ref msg,key);}
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var p=PointToScreen(e.Location);
            if(lastMouse==p)return;
            lastMouse=p;
            int i=IndexAt(e.Location);
            bool clear=ClearBounds.Contains(e.Location);
            Cursor=(i>=0 || clear)?Cursors.Hand:e.Y<Header?Cursors.IBeam:Cursors.Default;
            if(i>=0)SelectIndex(i);
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if(e.Button!=MouseButtons.Left || dead)return;
            Query.Focus();
            int i=IndexAt(e.Location);
            pressedKey=i<0?null:results[i].Key;
            if(i>=0)SelectIndex(i);
            else if(ClearBounds.Contains(e.Location))
            {
                if(Query.TextLength==0)Close();else Query.Clear();
            }
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            int i=IndexAt(e.Location);
            string old=pressedKey;pressedKey=null;
            if(e.Button==MouseButtons.Left && i>=0 && results[i].Key==old){
                SelectIndex(i);OpenSelected();
            }
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if(e.Delta==0 || Grid || results.Count<=PageSize)return;
            int next=Math.Min(results.Count-PageSize,Math.Max(0,first-Math.Sign(e.Delta)*3));
            if(first==next)return;
            selected=next+(selected-first);first=next;chosen=true;problem=null;waiting=false;
            Query.AccessibleDescription=SelectedTitle;
            ScheduleIcons();Invalidate();
        }
        internal Func<FoundApp,bool> Launch;
        void OpenSelected()
        {
            if(opening || dead || Query.Composing)return;
            if(!Grid && installed==null && results.Count==0)
            {
                waiting=true;Invalidate();return;
            }
            if(selected<0 || selected>=results.Count)return;
            opening=true;
            try
            {
                var app=results[selected];
                if(Launch!=null?Launch(app):app.Open()){Close();return;}
            }
            catch(Exception){/* Keep the query and selection available for correction. */}
            finally{opening=false;}
            problem="Couldn’t open this app";
            Invalidate();Activate();Query.Focus();
        }

        protected override void Dispose(bool disposing)
        {
            if(disposing && !dead)
            {
                dead=true;
                StopIcons();
                if(inputFont!=null)inputFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
