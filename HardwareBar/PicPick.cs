using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace HardwareBar
{
    // PicPick owns the capture and the output settings. Only use the shortcut
    // assigned to Region. Never assume the factory Shift+Print Screen mapping.
    internal static class PicPick
    {
        static readonly string Exe=Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.ProgramFilesX86),"PicPick","picpick.exe");
        static readonly string Ini=Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.ApplicationData),"PicPick","picpick.ini");
        public static bool Installed { get {return File.Exists(Exe);} }
        static bool pending;

        internal static Keys[] RegionKeys(IEnumerable<string> lines)
        {
            bool active=false;
            foreach(var raw in lines)
            {
                string line=raw.Trim();
                if(line.StartsWith("["))active=line.Equals("[HotKeys3]",StringComparison.OrdinalIgnoreCase);
                if(!active || !line.StartsWith("SelectCapture=",StringComparison.OrdinalIgnoreCase)) continue;
                string code=line.Substring(line.IndexOf('=')+1).Trim();
                if(code.Length!=5 || !code.EndsWith("49",StringComparison.Ordinal))return null;
                var result=new List<Keys>();
                var modifiers=new[]{Keys.LShiftKey,Keys.LControlKey,Keys.LMenu};
                for(int i=0;i<3;i++)
                {
                    if(code[i]=='2')result.Add(modifiers[i]);
                    else if(code[i]!='1')return null;
                }
                result.Add(Keys.PrintScreen);
                return result.ToArray();
            }
            return null;
        }

        static bool Running()
        {
            using(var self=Process.GetCurrentProcess())
            foreach(var process in Process.GetProcessesByName("picpick"))
            using(process)
            {
                try { if(process.SessionId==self.SessionId && !process.HasExited &&
                    String.Equals(process.MainModule.FileName,Exe,StringComparison.OrdinalIgnoreCase))return true; }
                catch(InvalidOperationException) {}
                catch(System.ComponentModel.Win32Exception) {}
            }
            return false;
        }

        public static async void Capture(Action<Keys[]> prepare=null,Action finished=null)
        {
            if(pending)return;
            pending=true;
            try
            {
                if(!Installed)throw new InvalidOperationException(
                    "PicPick was not found. Right-click the bar and select Screenshot tool to switch apps.");
                if(prepare!=null && File.Exists(Ini))prepare(RegionKeys(File.ReadLines(Ini)));
                if(!Running())
                {
                    using(Process.Start(new ProcessStartInfo(Exe,"/startup") {
                        UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(Exe) })){}
                    // The tray process registers global shortcuts after its UI initializes.
                    await Task.Delay(4500);
                }
                else await Task.Delay(100); // let the camera's tooltip disappear
                if(!Running())throw new InvalidOperationException("Open PicPick and try again.");
                var keys=RegionKeys(File.ReadLines(Ini));
                if(keys==null)throw new InvalidOperationException(
                    "In PicPick Options → Hotkeys, assign a Print Screen shortcut to Region, then try again.");
                if((Control.ModifierKeys&(Keys.Control|Keys.Shift|Keys.Alt))!=0)
                    throw new InvalidOperationException("Release Ctrl, Alt and Shift before clicking the camera.");
                Host.SendChord(keys);
                if(finished!=null)await Task.Delay(150);
            }
            catch(Exception ex) { MessageBox.Show(ex.Message,"Hardware Bar · PicPick"); }
            finally { pending=false; if(finished!=null)finished(); }
        }
    }
}
