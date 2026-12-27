using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace HardwareBar
{
    // The two applications are independent. Always locate the companion
    // relative to this installation, never via PATH or the current folder.
    internal static class Windual
    {
        internal const string SettingsEvent=@"Local\Windual_HardwareBar_Settings_1";
        internal static string LumaPath(string barDir)
        {
            var root=Directory.GetParent(barDir);
            return root==null ? "" : Path.Combine(root.FullName,"Luma","Luma.exe");
        }
        internal static bool Available {get{return File.Exists(LumaPath(Application.StartupPath));}}
        internal static bool Launch(bool edit,bool frequent=false)
        {
            var path=LumaPath(Application.StartupPath);
            try
            {
                if(!File.Exists(path))return false;
                var start=new ProcessStartInfo{
                    FileName=path,Arguments=frequent?"--frequent":edit?"--widgets":"--desktop",
                    UseShellExecute=false, WorkingDirectory=Path.GetDirectoryName(path)
                };
                using(var program=Process.Start(start)){return program!=null;}
            }
            catch(System.ComponentModel.Win32Exception){return false;}
            catch(InvalidOperationException){return false;}
        }
        internal static void OpenFrequent()
        {
            if(!Launch(false,true))MessageBox.Show("Open Luma to see your most used apps.","Windual");
        }
        internal static void OpenWidgets()
        {
            if(!Launch(true))MessageBox.Show("Build Luma in the Windual folder to open desktop widgets.","Windual");
        }
    }

    internal sealed partial class Controller
    {
        // An existing bar receives --settings without restarting the appbar,
        // interrupting a countdown or losing its pinned panels.
        readonly EventWaitHandle settingsRequest;
        void OpenSettingsFromLuma()
        {
            if(disposed||bars.Count==0)return;
            var bar=bars.FirstOrDefault(b=>b.Target.DeviceName==Config.Preferred().DeviceName)??bars.First();
            var rect=bar.Bounds;
            var p=Config.Edge==BarEdge.Right&&Config.FullWidth?
                new Point(rect.Left-8,rect.Bottom-42):
                Config.Edge==BarEdge.Left&&Config.FullWidth?new Point(rect.Right+8,rect.Bottom-42):
                    new Point(rect.Right-60,rect.Bottom+4);
            ShowMenu(p);
        }
    }
}
