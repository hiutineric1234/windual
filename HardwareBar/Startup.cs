using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace HardwareBar
{
    // A shortcut for this user only. Leave unrelated startup items alone.
    internal static class Startup
    {
        static readonly string Folder=Environment.GetFolderPath(Environment.SpecialFolder.Startup);
        static readonly string Link=Path.Combine(Folder,"Hardware Bar.lnk");
        public static bool Enabled { get { return File.Exists(Link); } }
        public static void Set(bool enabled)
        {
            if (String.IsNullOrEmpty(Folder)) throw new IOException("Windows could not locate the Startup folder.");
            if(!enabled && !Enabled) return;
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
            dynamic shortcut=null;
            try
            {
                shortcut=shell.CreateShortcut(Link);
                if(Enabled && !String.Equals((string)shortcut.TargetPath,Application.ExecutablePath,StringComparison.OrdinalIgnoreCase))
                    throw new IOException("There is already a different Hardware Bar shortcut in the Startup folder.");
                if(enabled)
                {
                    shortcut.TargetPath=Application.ExecutablePath;
                    shortcut.WorkingDirectory=Application.StartupPath;
                    shortcut.Description="Hardware Bar";
                    shortcut.Save();
                }
                else File.Delete(Link);
            }
            finally
            {
                if(shortcut!=null)Marshal.FinalReleaseComObject(shortcut);
                Marshal.FinalReleaseComObject(shell);
            }
        }
    }
}
