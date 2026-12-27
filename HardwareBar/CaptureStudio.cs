using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace HardwareBar
{
    // Luma sends one local signal per click. Waits are idle until requested,
    // and carry no paths, pixels or instructions to start recording.
    internal sealed class DesktopCapture : IDisposable
    {
        readonly EventWaitHandle screenshot,gif;
        RegisteredWaitHandle shotWait,gifWait;
        internal DesktopCapture(string suffix="")
        {
            screenshot=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Windual_Screenshot_1"+suffix);
            gif=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Windual_RecordGif_1"+suffix);
        }
        internal bool Request(string[] args)
        {
            if(args.Contains("--capture"))return screenshot.Set();
            if(args.Contains("--gif"))return gif.Set();
            return false;
        }
        internal void Listen(Action<bool> select)
        {
            shotWait=ThreadPool.RegisterWaitForSingleObject(screenshot,(o,t)=>select(false),null,Timeout.Infinite,false);
            gifWait=ThreadPool.RegisterWaitForSingleObject(gif,(o,t)=>select(true),null,Timeout.Infinite,false);
        }
        public void Dispose()
        {
            if(shotWait!=null)shotWait.Unregister(null);
            if(gifWait!=null)gifWait.Unregister(null);
            screenshot.Dispose();gif.Dispose();
        }
    }

    internal sealed class CaptureStudio : IDisposable
    {
        readonly List<CaptureSelection> overlays=new List<CaptureSelection>();
        CaptureRecorder recorder;
        CaptureEditor editor;
        int generation;
        bool preparing,disposed;
        internal bool Gif {get;private set;}
        internal bool Busy {get{return preparing || overlays.Count>0 || recorder!=null;}}
        internal bool HasPreview {get{return editor!=null && !editor.IsDisposed;}}
        internal void Preview()
        {
            if(!HasPreview || Busy)return;
            if(editor.WindowState==FormWindowState.Minimized)editor.WindowState=FormWindowState.Normal;
            editor.Show();editor.Activate();
        }
        internal async void Begin(Screen target,bool gif)
        {
            if(disposed)return;
            if(recorder!=null){recorder.Activate();return;}
            if(overlays.Count>0){SetMode(gif);return;}
            if(preparing || (HasPreview && !editor.MayReplace()))return;
            int request=++generation;
            preparing=true;Gif=gif;
            if(HasPreview)editor.Hide();
            // Let the camera tooltip and any transient menus leave the desktop.
            await Task.Delay(155);
            if(disposed || request!=generation)return;
            try
            {
                var screens=Screen.AllScreens.OrderBy(s=>s.DeviceName==target.DeviceName?1:0).ToArray();
                foreach(var screen in screens)
                {
                    var snapshot=CapturePixels.Read(screen.Bounds,false,Rectangle.Empty);
                    try{overlays.Add(new CaptureSelection(this,screen,snapshot));}
                    catch{snapshot.Dispose();throw;}
                }
                foreach(var view in overlays)view.Present();
                overlays.Last().Activate();
                preparing=false;
            }
            catch(Exception ex){Fail("Could not select a screen. "+ex.Message);}
        }
        internal void SetMode(bool gif)
        {
            Gif=gif;
            foreach(var view in overlays)view.Invalidate();
        }
        internal void Select(CaptureSelection view,Rectangle r)
        {
            if(!overlays.Contains(view))return;
            try
            {
                var screen=view.Display;
                if(!Gif){Finish(new CaptureDocument(view.Extract(r)),screen,"");return;}
                r.Offset(screen.Bounds.Location);
                ClearViews();
                recorder=new CaptureRecorder(this,screen,r);
                recorder.Present();
            }
            catch(Exception ex){Fail("Cannot capture this region. "+ex.Message);}
        }
        void ClearViews()
        {
            generation++;preparing=false;
            foreach(var view in overlays)view.Dispose();
            overlays.Clear();
            if(recorder!=null){recorder.Dispose();recorder=null;}
        }
        internal void Cancel()
        {
            if(!Busy)return;
            ClearViews();Preview();
        }
        internal void Interrupt()
        {
            if(!Busy)return;
            ClearViews();
            if(HasPreview){editor.WindowState=FormWindowState.Minimized;editor.Show();}
        }
        internal void Fail(string message)
        {
            ClearViews();Preview();
            if(!disposed)MessageBox.Show(message,"Windual · Capture",MessageBoxButtons.OK,MessageBoxIcon.Information);
        }
        internal void Finish(CaptureDocument result,Screen screen,string note)
        {
            ClearViews();
            CaptureEditor next=null;
            try
            {
                next=new CaptureEditor(result,screen,note);
                next.NewCapture=()=>Begin(Screen.FromControl(next),false);
                next.FormClosed+=(o,e)=>{if(editor==next)editor=null;};
                next.Show();next.Activate();
                if(HasPreview)editor.Dispose();
                editor=next;
            }
            catch
            {
                if(next!=null)next.Dispose();else result.Dispose();
                throw;
            }
        }
        public void Dispose()
        {
            disposed=true;ClearViews();
            if(HasPreview)editor.Dispose();
        }
    }

    internal sealed partial class Controller
    {
        internal readonly CaptureStudio Studio=new CaptureStudio();
        void SelectArea(Screen screen,bool gif)
        {
            // The full suite uses the Rust application. The bar can still run
            // by itself if a user has only built the HardwareBar folder.
            if(Studio.Busy || Studio.HasPreview || !Windual.LaunchCapture(gif?"--gif":"--capture"))
                Studio.Begin(screen,gif);
        }
        internal void CaptureFromDesktop(bool gif)
        {
            try
            {
                dispatcher.BeginInvoke((Action)delegate{
                    if(disposed)return;
                    var screen=Screen.FromPoint(Cursor.Position);
                    ClosePanel();
                    SelectArea(screen,gif);
                });
            }
            catch(InvalidOperationException){} // The bar was closing when the signal arrived.
        }
        void VideoSelector()
        {
            ClosePanel();
            if(!Windual.LaunchCapture("--video"))
                MessageBox.Show("Could not open Windual Capture. Check the Capture folder.","Windual");
        }
        internal void Camera(Screen screen)
        {
            ClosePanel();
            if(Config.WindualCapture)
            {
                if(Windual.CaptureAvailable)VideoSelector();
                else SelectArea(screen,false);
            }
            else if(Config.UsePicPick)PicPick.Capture();
            else Host.KeysWin(Keys.S,shift:true);
        }
        void CameraProviders(ToolStripItemCollection list)
        {
            Add(list,Windual.CaptureAvailable?"Windual · Video, screenshot and GIF":"Windual · Screenshot and GIF",()=>Change(()=>{
                Config.WindualCapture=true;Config.Hidden.Remove(Item.Screenshot);
            }),Config.WindualCapture);
            Add(list,"PicPick · Region",()=>Change(()=>{
                Config.WindualCapture=false;Config.UsePicPick=true;Config.Hidden.Remove(Item.Screenshot);
            }),!Config.WindualCapture && Config.UsePicPick).Enabled=PicPick.Installed;
            Add(list,"Windows Snipping Tool",()=>Change(()=>{
                Config.WindualCapture=false;Config.UsePicPick=false;Config.Hidden.Remove(Item.Screenshot);
            }),!Config.WindualCapture && !Config.UsePicPick);
        }
        internal void CameraMenu(Screen screen,Point point)
        {
            ClosePanel();
            if(menu!=null)menu.Dispose();
            menu=BarMenuRenderer.CreateMenu();
            var list=menu.Items;
            if(Windual.CaptureAvailable)Add(list,"Record video…",VideoSelector);
            Add(list,"New screenshot",()=>SelectArea(screen,false));
            Add(list,"Record GIF…",()=>SelectArea(screen,true));
            if(Studio.HasPreview)Add(list,"Open preview",Studio.Preview);
            else if(Windual.CaptureOpen)Add(list,"Open preview",()=>Windual.LaunchCapture("--edit"));
            list.Add(new ToolStripSeparator());
            if(PicPick.Installed)Add(list,"Capture with PicPick",CaptureWithPicPick);
            DesktopChoices(list,Item.Screenshot);
            CaptureKeyMenu(list);
            CameraProviders(Add(list,"Default camera action").DropDownItems);
            BarMenuRenderer.ShowHere(menu,point);
        }
    }
}
