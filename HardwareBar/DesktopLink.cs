using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace HardwareBar
{
    // Only small, enumerated commands pass between the Windows host and
    // the desktop. Neither process reads the other's settings files.
    internal enum DesktopTool { Performance,Graphics,Network,Disk,TopApps,Frequent,Music,Capture,Notifications,Clipboard }

    internal sealed partial class DesktopLink
    {
        const int ToDesktop=0x8000+85,FromDesktop=0x8000+86;
        internal const int Query=0x100,Show=0x200,Hide=0x300,Preferences=0x400,Exit=0x500;
        internal const int Connected=1<<20;
        readonly Action quit;
        int lastState=-1;
        internal void RefreshAppearance(){lastState=-1;}
        IntPtr lastDesktop,failedDesktop;
        int retryAt,failedState=-1;
        [DllImport("user32.dll",CharSet=CharSet.Unicode,EntryPoint="SendMessageTimeoutW",ExactSpelling=true)]
        static extern IntPtr SendCommand(IntPtr target,int msg,IntPtr sender,IntPtr code,uint flags,uint timeout,out IntPtr result);
        internal static IntPtr DesktopWindow {get{return FindWindow("Luma.Desktop.Launcher.1",null);}}
        // Six layout combinations per style (three row counts and a glass
        // flag). Custom combinations live in a separate range above Exit.
        internal const int PreferenceCount=6*ColorStyles.Count*3, CustomPreferences=0x600;
        internal const int CustomCount=6*ColorStyles.Swatches*ColorStyles.Swatches*3;
        internal static bool IsPreference(long command)
        {
            return (command>=Preferences && command<Preferences+PreferenceCount) ||
                (command>=CustomPreferences && command<CustomPreferences+CustomCount);
        }
        internal static int Encode(Settings cfg)
        {
            int bits=(cfg.Glass?1:0)+cfg.AppRows*2;
            if(cfg.ColorStyle==ColorStyles.Custom)
                return CustomPreferences+bits+6*(cfg.Background+ColorStyles.Swatches*(cfg.Accent+ColorStyles.Swatches*cfg.Material));
            return Preferences+bits+6*(cfg.ColorStyle+ColorStyles.Count*cfg.Material);
        }
        internal static bool Apply(Settings cfg,int command)
        {
            if(!IsPreference(command))return false;
            bool custom=command>=CustomPreferences;
            int payload=command-(custom?CustomPreferences:Preferences);
            cfg.Glass=(payload&1)==1;cfg.AppRows=(payload/2)%3;
            int style=payload/6;
            if(custom)
            {
                cfg.ColorStyle=ColorStyles.Custom;
                cfg.Background=style%ColorStyles.Swatches;
                cfg.Accent=style/ColorStyles.Swatches%ColorStyles.Swatches;
                cfg.Material=style/(ColorStyles.Swatches*ColorStyles.Swatches);
            }
            else
            {
                cfg.ColorStyle=style%ColorStyles.Count;
                cfg.Material=style/ColorStyles.Count;
            }
            return true;
        }
        internal int Ask(int command)
        {
            return Ask(DesktopWindow,command);
        }
        int Ask(IntPtr window,int command)
        {
            if(disposed || !Companion(window))return 0;
            IntPtr answer;
            if(SendCommand(window,ToDesktop,Handle,new IntPtr(command),BlockAndAbort,(command==Query || IsPreference(command))?150u:750u,out answer)==IntPtr.Zero)return 0;
            return unchecked((int)answer.ToInt64());
        }
        void SyncPreferences()
        {
            var window=DesktopWindow;
            int values=Encode(tools.Config);
            if(window==lastDesktop && values==lastState)return;
            if(window==IntPtr.Zero){lastDesktop=failedDesktop=IntPtr.Zero;lastState=failedState=-1;return;}
            // Do not wait on a busy companion on every toolbar tick. A newly
            // opened desktop or changed preference gets an immediate attempt.
            if(window==failedDesktop && values==failedState && unchecked(retryAt-Environment.TickCount)>0)return;
            if(Ask(window,values)==1)
            {
                lastDesktop=window;lastState=values;failedDesktop=IntPtr.Zero;failedState=-1;
            }
            else
            {
                lastDesktop=IntPtr.Zero;lastState=-1;failedDesktop=window;failedState=values;
                retryAt=unchecked(Environment.TickCount+5000);
            }
        }
        void ReceiveCommand(ref Message m)
        {
            m.Result=IntPtr.Zero;
            if(disposed || !Companion(m.WParam))return;
            long raw=m.LParam.ToInt64();
            if(raw==SelectionReady)
            {
                if(OpenFrequent==null)return;
                IntPtr peer=m.WParam;
                try{
                    dispatch.BeginInvoke((Action)delegate{ReadSelection(peer);});
                    m.Result=new IntPtr(1);
                }catch(InvalidOperationException){}
                return;
            }
            if(raw!=Exit && !IsPreference(raw))return;
            int command=(int)raw;
            try
            {
                dispatch.BeginInvoke((Action)delegate{
                    if(disposed)return;
                    if(command==Exit){quit();return;}
                    var cfg=tools.Config;
                    if(Encode(cfg)!=command && Apply(cfg,command))
                    {
                        cfg.Save();
                        if(tools.Repaint!=null)tools.Repaint();
                    }
                });
                m.Result=new IntPtr(1);
            }catch(InvalidOperationException){}
        }
    }

    internal sealed partial class Controller
    {
        internal static DesktopTool? DesktopFor(Item item)
        {
            switch(item)
            {
                case Item.Clips:return DesktopTool.Clipboard;
                case Item.Music:return DesktopTool.Music;
                case Item.Screenshot:return DesktopTool.Capture;
                case Item.TopApps:return DesktopTool.TopApps;
                case Item.Cpu:case Item.Ram:return DesktopTool.Performance;
                case Item.Vram:case Item.Gpu:case Item.Heat:case Item.Fan:return DesktopTool.Graphics;
                case Item.Disk:return DesktopTool.Disk;
                case Item.Net:return DesktopTool.Network;
                default:return null;
            }
        }
        static readonly string[] DesktopNames={"Performance","Graphics card","Network","Disk activity","Top apps","Most used","Now playing","Capture","Notifications","Clipboard"};
        void DesktopChoices(ToolStripItemCollection menuItems,Item item)
        {
            var tool=DesktopFor(item);
            if(tool==null || desktopLink==null || !Windual.Available)return;
            int state=desktopLink.Ask(DesktopLink.Query);
            if((state&DesktopLink.Connected)==0)
            {
                Add(menuItems,"Manage desktop widgets…",Windual.OpenWidgets);
                return;
            }
            DesktopChoice(menuItems,tool.Value,state);
            if(item==Item.Cpu || item==Item.Ram || item==Item.Gpu)DesktopChoice(menuItems,DesktopTool.TopApps,state);
        }
        void DesktopChoice(ToolStripItemCollection items,DesktopTool tool,int state)
        {
            int index=(int)tool;
            bool visible=(state&(1<<index))!=0;
            string name=DesktopNames[index];
            Add(items,(visible?"Remove ":"Show ")+name+(visible?" from desktop":" on desktop"),()=>{
                if(desktopLink.Ask((visible?DesktopLink.Hide:DesktopLink.Show)+index)!=1)
                    MessageBox.Show("Could not update "+name+". Open Widgets to check the desktop layout.","Windual");
            });
        }
        void ExitWindual()
        {
            if(disposed)return;
            if(desktopLink!=null && DesktopLink.DesktopWindow!=IntPtr.Zero && Windual.Available)
            {
                int result=desktopLink.Ask(DesktopLink.Exit);
                if(result==2){MessageBox.Show("Finish editing the open shortcut or group before exiting.","Windual");return;}
                if(result!=1 && DesktopLink.DesktopWindow!=IntPtr.Zero &&
                    MessageBox.Show("The desktop did not respond. Exit just the toolbar?","Windual",
                        MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
            }
            ExitThread();
        }
    }
}
