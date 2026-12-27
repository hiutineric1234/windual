using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace HardwareBar
{
    // A message-only window receives a single registered combination. There is
    // no keyboard hook, foreground polling or synthetic key press.
    internal sealed class CaptureKey : NativeWindow, IDisposable
    {
        const int Hotkey=0x0312, Id=0x4970;
        const uint NoRepeat=0x4000, Ctrl=2;
        [DllImport("user32.dll",SetLastError=true)]
        static extern bool RegisterHotKey(IntPtr window,int id,uint modifiers,uint key);
        [DllImport("user32.dll",SetLastError=true)]
        static extern bool UnregisterHotKey(IntPtr window,int id);
        readonly Action choose;
        internal int Active {get;private set;}
        internal static readonly string[] Labels={"Off","Print Screen","Ctrl + Print Screen"};
        internal CaptureKey(Action choose)
        {
            this.choose=choose;
            CreateHandle(new CreateParams{Caption="Windual Capture Key",Parent=new IntPtr(-3)});
        }
        internal static uint Modifiers(int mode){return mode==2?Ctrl:0;}
        internal static bool Conflicts(int mode,Keys[] region)
        {
            if(region==null)return false;
            return (mode==1 && region.Length==1 && region[0]==Keys.PrintScreen) ||
                (mode==2 && region.Length==2 && region[0]==Keys.LControlKey && region[1]==Keys.PrintScreen);
        }
        internal static bool Matches(int mode,int id,int keys)
        {
            return (mode==1 || mode==2) && id==Id+mode &&
                ((keys>>16)&0xffff)==(int)Keys.PrintScreen && (keys&15)==Modifiers(mode);
        }
        internal bool Select(int mode)
        {
            if(mode==Active)return true;
            if(mode<0 || mode>=Labels.Length || Handle==IntPtr.Zero)return false;
            if(mode!=0 && !RegisterHotKey(Handle,Id+mode,Modifiers(mode)|NoRepeat,(uint)Keys.PrintScreen))
                return false;
            if(Active!=0)UnregisterHotKey(Handle,Id+Active);
            Active=mode;
            return true;
        }
        protected override void WndProc(ref Message m)
        {
            if(m.Msg==Hotkey && Matches(Active,(int)m.WParam.ToInt64(),(int)m.LParam.ToInt64()))
            {
                choose();
                return;
            }
            base.WndProc(ref m);
        }
        public void Dispose()
        {
            if(Handle==IntPtr.Zero)return;
            Select(0);
            DestroyHandle();
        }
    }

    internal sealed partial class Controller
    {
        CaptureKey hotkey;
        internal void EnableCaptureKey()
        {
            hotkey=new CaptureKey(delegate{
                if(disposed)return;
                if(menu!=null && menu.Visible)menu.Close();
                VideoSelector();
            });
            ApplyCaptureKey();
        }
        void ApplyCaptureKey()
        {
            if(hotkey==null)return;
            int mode=Config.WindualCapture && Windual.CaptureAvailable ? Config.CaptureKeyMode : 0;
            if(!hotkey.Select(mode))
            {
                tray.ShowBalloonTip(4000,"Windual Capture",
                    CaptureKey.Labels[mode]+" is in use. Right-click the camera to choose another shortcut.",ToolTipIcon.Info);
            }
        }
        void ChooseCaptureKey(int mode)
        {
            if(hotkey==null)return;
            if(!hotkey.Select(mode))
            {
                MessageBox.Show(CaptureKey.Labels[mode]+" is in use. Choose another shortcut or release it in the other app.",
                    "Windual Capture",MessageBoxButtons.OK,MessageBoxIcon.Information);
                return;
            }
            Config.CaptureKeyMode=mode;
            Config.Save();
        }
        void CaptureKeyMenu(ToolStripItemCollection into)
        {
            if(!Windual.CaptureAvailable)return;
            var root=Add(into,"Capture shortcut");
            int active=hotkey==null?0:hotkey.Active;
            for(int i=0;i<CaptureKey.Labels.Length;i++)
            {
                int value=i;
                var item=Add(root.DropDownItems,CaptureKey.Labels[i],()=>ChooseCaptureKey(value),active==i);
                item.Enabled=value==0 || Config.WindualCapture;
            }
            if(!Config.WindualCapture)Add(root.DropDownItems,"Select Windual as the camera app to enable").Enabled=false;
            else if(Config.CaptureKeyMode!=active)
                Add(root.DropDownItems,CaptureKey.Labels[Config.CaptureKeyMode]+" unavailable").Enabled=false;
        }
        void CaptureWithPicPick()
        {
            // A one-off PicPick capture should leave an unrelated shortcut
            // alone. Only yield an exact match, before PicPick registers it.
            bool released=false;
            PicPick.Capture(delegate(Keys[] region) {
                if(hotkey!=null && CaptureKey.Conflicts(hotkey.Active,region))
                    released=hotkey.Select(0);
            },delegate {
                if(released && !disposed && hotkey.Active==0)ApplyCaptureKey();
            });
        }
    }
}
