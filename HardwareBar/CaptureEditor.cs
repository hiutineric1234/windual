using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace HardwareBar
{
    internal sealed partial class CaptureEditor : Form
    {
        internal Action NewCapture;
        readonly CaptureDocument doc;
        readonly Timer timer=new Timer{Interval=35};
        readonly ToolTip hint=new ToolTip{InitialDelay=450,ReshowDelay=100,ShowAlways=true};
        Font typingFont;
        readonly TextBox input=new TextBox{Visible=false,BorderStyle=BorderStyle.FixedSingle,MaxLength=220};
        readonly Color[] colors={Color.FromArgb(255,83,112),Color.FromArgb(255,204,65),
            Color.FromArgb(71,222,200),Color.FromArgb(102,169,255),Color.White,Color.Black};
        CaptureTool tool=CaptureTool.Arrow;
        int color,weight=1,hot=-1,pressed=-1,frame,displayed=-1,exported=-1;
        Bitmap cached;
        bool playing,exporting,panning;
        long nextFrame,clearAt;
        string status="";
        float scale,preferredScale,zoom;
        PointF pan,last,writing;
        CaptureEdit draft;
        int slide,trimIn,trimOut;
        const int Header=111,Foot=48,Track=47;
        const int New=10,Save=11,Copy=12,Still=13,Undo=14,Redo=15,Thickness=16,
            Smaller=17,Larger=18,Fit=19,Actual=20,Play=21,Shade=30;
        static long Now { get{return System.Diagnostics.Stopwatch.GetTimestamp()*1000/System.Diagnostics.Stopwatch.Frequency;} }
        int W {get{return (int)Math.Floor(ClientSize.Width/scale);}}
        int H {get{return (int)Math.Floor(ClientSize.Height/scale);}}
        internal CaptureEditor(CaptureDocument book,Screen screen,string note)
        {
            doc=book;frame=book.First;
            Text="Windual  ·  Capture";
            BackColor=CaptureChrome.Panel;ForeColor=CaptureChrome.Ink;
            AutoScaleMode=AutoScaleMode.None;StartPosition=FormStartPosition.Manual;
            FormBorderStyle=FormBorderStyle.Sizable;KeyPreview=true;DoubleBuffered=true;ResizeRedraw=true;
            ShowIcon=false;
            var work=screen.WorkingArea;
            preferredScale=Math.Min(Host.DpiScale(screen),Math.Min(work.Width/860f,work.Height/540f));
            scale=preferredScale;
            MinimumSize=new Size((int)(818*scale),(int)(452*scale));
            int width=Math.Min(work.Width-20,(int)Math.Max(872*scale,Math.Min(1150*scale,doc.Size.Width+86*scale)));
            int height=Math.Min(work.Height-24,(int)Math.Max(578*scale,Math.Min(805*scale,doc.Size.Height+265*scale)));
            Bounds=new Rectangle(work.Left+(work.Width-width)/2,work.Top+(work.Height-height)/2,width,height);
            input.ForeColor=CaptureChrome.Ink;input.BackColor=CaptureChrome.Panel;
            input.KeyDown+=(o,e)=>{
                if(e.KeyCode==Keys.Enter || e.KeyCode==Keys.Escape)
                {e.SuppressKeyPress=true;e.Handled=true;EndText(e.KeyCode==Keys.Enter);}
            };
            input.LostFocus+=(o,e)=>EndText(true);
            Controls.Add(input);timer.Tick+=(o,e)=>Advance();
            if(!String.IsNullOrEmpty(note))Notify(note);
        }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            WindowsGlass.Apply(Handle,true);
        }
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if(doc.Animated && doc.Count>1)SetPlaying(true);
        }
        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if(preferredScale<=0 || doc==null)return;
            scale=Math.Max(.25f,Math.Min(preferredScale,Math.Min(ClientSize.Width/802f,ClientSize.Height/386f)));
            if(input.Visible)EndText(true);
            Invalidate();
        }
        protected override void WndProc(ref Message m)
        {
            if(m.Msg==0x02e0)
            {
                int value=m.WParam.ToInt32()&0xffff;
                if(value>=72 && value<=768)preferredScale=value/96f;
            }
            base.WndProc(ref m);
            if(m.Msg==0x02e0 && doc!=null)OnResize(EventArgs.Empty);
        }
        void Notify(string text)
        {
            status=text;clearAt=Now+4200;timer.Start();Invalidate();
        }
        void SetPlaying(bool run)
        {
            playing=run && doc.Animated && doc.Last>doc.First && !exporting;
            if(playing){nextFrame=Now+doc.Time(frame+1)-doc.Time(frame);timer.Start();}
            else if(status=="")timer.Stop();
            Invalidate();
        }
        void Advance()
        {
            long now=Now;
            if(status!="" && now>=clearAt){status="";Invalidate();}
            if(playing && Visible && WindowState!=FormWindowState.Minimized && now>=nextFrame)
            {
                frame=frame>=doc.Last?doc.First:frame+1;
                nextFrame=Math.Max(now,nextFrame)+doc.Time(frame+1)-doc.Time(frame);
                Invalidate();
            }
            if(!playing && status=="")timer.Stop();
        }
        Bitmap Current()
        {
            if(displayed!=frame)
            {
                if(cached!=null && doc.Animated)cached.Dispose();
                cached=doc.Frame(frame);displayed=frame;
            }
            return cached;
        }
        internal bool MayReplace()
        {
            if(exporting)return false;
            EndText(true);
            return (!doc.Animated && !doc.CanUndo) || exported==doc.Revision ||
                MessageBox.Show(this,"Discard this capture? Copy or save it first if you want to keep it.",
                    "Windual · Capture",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if(e.CloseReason==CloseReason.UserClosing && !MayReplace())e.Cancel=true;
            base.OnFormClosing(e);
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing)
            {
                timer.Dispose();hint.Dispose();
                if(typingFont!=null){input.Font=null;typingFont.Dispose();typingFont=null;}
                if(cached!=null && doc.Animated)cached.Dispose();
                cached=null;
                if(!exporting)doc.Dispose();
            }
            base.Dispose(disposing);
        }
        async void Output(bool save,bool single)
        {
            if(exporting)return;
            EndText(true);SetPlaying(false);
            bool gif=doc.Animated && !single;
            string destination=null;
            try
            {
                if(save)
                {
                    using(var dialog=new SaveFileDialog())
                    {
                        dialog.Title=gif?"Save animated GIF":"Save screenshot";
                        dialog.Filter=gif?"Animated GIF (*.gif)|*.gif":"PNG image (*.png)|*.png";
                        dialog.DefaultExt=gif?"gif":"png";
                        dialog.FileName="Windual "+DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss");
                        dialog.OverwritePrompt=true;dialog.AddExtension=true;
                        if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                        destination=dialog.FileName;
                    }
                }
                exporting=true;
                if(!gif && !save)
                {
                    using(var image=doc.Render(frame))
                        Clipboard.SetDataObject(CaptureOutput.Picture(image),true,8,45);
                    Notify(single?"Frame copied. Paste it with Ctrl + V.":"Image copied. Paste it with Ctrl + V.");
                }
                else
                {
                    Notify(gif?"Preparing GIF…":"Saving image…");UseWaitCursor=true;
                    byte[] bytes=await Task.Run(()=>doc.Export());
                    if(IsDisposed)return;
                    if(save)
                    {
                        await Task.Run(()=>File.WriteAllBytes(destination,bytes));
                        if(IsDisposed)return;
                        Notify("Saved  ·  "+Path.GetFileName(destination));
                    }
                    else
                    {
                        CaptureOutput.CopyGif(bytes);
                        Notify("GIF copied as a file. Paste it with Ctrl + V.");
                    }
                }
                if(!single)exported=doc.Revision;
            }
            catch(Exception ex)
            {
                if(!IsDisposed)MessageBox.Show(this,ex.Message,"Windual · "+(save?"Save":"Copy"),
                    MessageBoxButtons.OK,MessageBoxIcon.Warning);
            }
            finally
            {
                exporting=false;
                if(IsDisposed)doc.Dispose();
                else{UseWaitCursor=false;Invalidate();}
            }
        }
        void ActionFor(int id)
        {
            if(exporting || id<0)return;
            EndText(true);
            if(id<7){tool=(CaptureTool)id;Invalidate();return;}
            if(id>=Shade && id<Shade+colors.Length){color=id-Shade;Invalidate();return;}
            if(id==Thickness){weight=(weight+1)%3;Notify(new[]{"Fine stroke","Medium stroke","Bold stroke"}[weight]);return;}
            switch(id)
            {
                case New:if(NewCapture!=null)NewCapture();break;
                case Save:Output(true,false);break;
                case Copy:Output(false,false);break;
                case Still:Output(false,true);break;
                case Undo:ChangeHistory(false);break;
                case Redo:ChangeHistory(true);break;
                case Fit:zoom=0;pan=PointF.Empty;Invalidate();break;
                case Actual:ZoomAt(Center,1);break;
                case Smaller:ZoomAt(Center,Zoom/1.3f);break;
                case Larger:ZoomAt(Center,Zoom*1.3f);break;
                case Play:SetPlaying(!playing);break;
            }
        }
        void ChangeHistory(bool redo)
        {
            SetPlaying(false);draft=null;
            var before=doc.Crop;
            if(redo)doc.Redo();else doc.Undo();
            if(before!=doc.Crop){zoom=0;pan=PointF.Empty;}
            frame=Math.Max(doc.First,Math.Min(doc.Last,frame));Invalidate();
        }
        void BeginText(Point cursor)
        {
            writing=ImagePoint(cursor);
            input.Text="";
            var oldFont=typingFont;
            typingFont=new Font("Segoe UI Semibold",Math.Max(14,Math.Min(32*scale,Stroke*6*Zoom)),GraphicsUnit.Pixel);
            input.Font=typingFont;
            if(oldFont!=null)oldFont.Dispose();
            int w=Math.Min(ClientSize.Width-16,(int)(330*scale));
            input.Width=w;
            input.Location=new Point(Math.Max(8,Math.Min(ClientSize.Width-8-w,cursor.X)),
                Math.Max(10,Math.Min((int)Viewport.Bottom-input.Height,cursor.Y)));
            input.Show();input.Focus();
        }
        void EndText(bool commit)
        {
            if(!input.Visible)return;
            string text=input.Text.Trim();
            input.Hide();
            if(commit && text.Length>0)doc.Apply(new CaptureEdit{
                Tool=CaptureTool.Text,Text=text,Start=writing,Color=colors[color],Width=Stroke});
            Invalidate();
        }
        protected override bool ProcessCmdKey(ref Message m,Keys key)
        {
            if(input.Visible && key!= (Keys.Control|Keys.S))return base.ProcessCmdKey(ref m,key);
            if(exporting)return true;
            if(key==Keys.Escape)
            {
                if(draft!=null || panning || slide!=0)
                {draft=null;panning=false;slide=0;Capture=false;Invalidate();}
                else Close();
                return true;
            }
            if(draft!=null || panning || slide!=0)return true;
            switch(key)
            {
                case Keys.Control|Keys.C:ActionFor(Copy);break;
                case Keys.Control|Keys.S:ActionFor(Save);break;
                case Keys.Control|Keys.N:ActionFor(New);break;
                case Keys.Control|Keys.Z:ActionFor(Undo);break;
                case Keys.Control|Keys.Shift|Keys.Z:
                case Keys.Control|Keys.Y:ActionFor(Redo);break;
                case Keys.Control|Keys.D0:ActionFor(Fit);break;
                case Keys.Control|Keys.D1:ActionFor(Actual);break;
                case Keys.Space:if(doc.Animated)ActionFor(Play);break;
                default:return base.ProcessCmdKey(ref m,key);
            }
            return true;
        }
    }
}
