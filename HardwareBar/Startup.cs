using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace HardwareBar
{
    // One sign-in shortcut for this installation. A release may replace
    // owned legacy shortcuts, never similarly named links to other apps.
    internal static class Startup
    {
        static readonly string Folder=Environment.GetFolderPath(Environment.SpecialFolder.Startup);
        static string Target {get{return File.Exists(Windual.HostFile)?Windual.HostFile:Application.ExecutablePath;}}
        static bool Matches(dynamic shell,string path,string target,string args)
        {
            if(!File.Exists(path))return false;
            dynamic link=null;
            try{
                link=shell.CreateShortcut(path);
                return String.Equals((string)link.TargetPath,target,StringComparison.OrdinalIgnoreCase) &&
                    String.Equals(((string)link.Arguments??"").Trim(),args,StringComparison.OrdinalIgnoreCase);
            }
            finally{if(link!=null)Marshal.FinalReleaseComObject(link);}
        }
        internal static bool EnabledAt(string folder,string target)
        {
            var path=Path.Combine(folder,"Windual.lnk");
            if(!File.Exists(path))return false;
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
            try{return Matches(shell,path,target,"--startup");}
            finally{Marshal.FinalReleaseComObject(shell);}
        }
        public static bool Enabled
        {
            get{try{return EnabledAt(Folder,Target);}catch(Exception){return false;}}
        }
        public static void Set(bool enabled){SetAt(Folder,Windual.Root,Target,enabled);}
        internal static void SetAt(string folder,string root,string target,bool enabled)
        {
            if(String.IsNullOrEmpty(folder) || !Directory.Exists(folder))throw new IOException("Startup folder is unavailable.");
            if(enabled && !File.Exists(target))throw new IOException("Windual could not be located.");
            string path=Path.Combine(folder,"Windual.lnk");
            string bar=Path.Combine(folder,"Hardware Bar.lnk"),widgets=Path.Combine(folder,"Luma desktop.lnk");
            string oldBar=Path.Combine(root,"HardwareBar","HardwareBar.exe");
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
            dynamic shortcut=null;
            try
            {
                bool owned=Matches(shell,path,target,"--startup");
                if(!owned && File.Exists(path))throw new IOException("Another startup shortcut is named Windual.");
                bool ownBar=Matches(shell,bar,oldBar,"") || Matches(shell,bar,oldBar,"--windual");
                bool ownWidgets=Matches(shell,widgets,Path.Combine(root,"Luma","Luma.exe"),"--startup");
                if(enabled && !owned)
                {
                    shortcut=shell.CreateShortcut(path);
                    shortcut.TargetPath=target;
                    shortcut.WorkingDirectory=Path.GetDirectoryName(target);
                    shortcut.Arguments="--startup";
                    shortcut.Description="Restore the Windual toolbar and widgets at sign-in";
                    shortcut.Save();
                    if(!Matches(shell,path,target,"--startup"))throw new IOException("Cannot verify the Windual startup shortcut.");
                }
                if(ownBar)File.Delete(bar);
                if(ownWidgets)File.Delete(widgets);
                if(!enabled && owned)File.Delete(path);
            }
            finally
            {
                if(shortcut!=null)Marshal.FinalReleaseComObject(shortcut);
                Marshal.FinalReleaseComObject(shell);
            }
        }
    }
}
