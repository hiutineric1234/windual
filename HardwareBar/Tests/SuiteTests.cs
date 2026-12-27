using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using HardwareBar;

internal static class SuiteTests
{
    static void Expect(bool ok,string text)
    {
        if(!ok)throw new Exception(text);
        Console.WriteLine("PASS  "+text);
    }
    static void Link(string path,string target,string args)
    {
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
        dynamic shortcut=null;
        try
        {
            shortcut=shell.CreateShortcut(path);
            shortcut.TargetPath=target;shortcut.Arguments=args;
            shortcut.Save();
        }
        finally
        {
            if(shortcut!=null)Marshal.FinalReleaseComObject(shortcut);
            Marshal.FinalReleaseComObject(shell);
        }
    }
    static void TestAppPacket()
    {
        byte[] data;
        using(var stream=new MemoryStream())
        using(var writer=new BinaryWriter(stream))
        {
            var name=System.Text.Encoding.UTF8.GetBytes("範例");
            writer.Write((byte)1);writer.Write((ushort)name.Length);writer.Write(3);
            writer.Write(-1.0);writer.Write(123456.0);writer.Write(2.5);writer.Write(name);
            data=stream.ToArray();
        }
        var input=Environment.GetEnvironmentVariable("WINDUAL_APPS_TEST_INPUT");
        if(!String.IsNullOrEmpty(input))
            Expect(Convert.ToBase64String(data)==Convert.ToBase64String(File.ReadAllBytes(input)),
                "Rust Top apps sample matches the toolbar packet format");
        var rows=DesktopLink.DecodeApps(data);
        Expect(rows!=null && rows.Count==1 && rows[0].Name=="範例" && rows[0].Count==3 &&
            double.IsNaN(rows[0].Cpu) && rows[0].Memory==123456 && rows[0].Gpu==2.5,
            "Shared Top apps accepts Unicode and missing CPU samples");
        for(int n=0;n<data.Length;n++)
        {
            var shortRow=new byte[n];
            Array.Copy(data,shortRow,n);
            if(DesktopLink.DecodeApps(shortRow)!=null)throw new Exception("Truncated usage packet");
        }
        foreach(int index in new[]{0,2,6,31})
        {
            var invalid=(byte[])data.Clone();invalid[index]=255;
            if(DesktopLink.DecodeApps(invalid)!=null)throw new Exception("Bad usage field");
        }
        var nan=(byte[])data.Clone();BitConverter.GetBytes(double.NaN).CopyTo(nan,7);
        var tail=new byte[data.Length+1];data.CopyTo(tail,0);
        Expect(DesktopLink.DecodeApps(nan)==null && DesktopLink.DecodeApps(tail)==null,
            "Shared Top apps rejects invalid readings, sizes and text");
    }
    internal static void Run()
    {
        TestAppPacket();
        Expect(Windual.RequestsToolbar(new string[0]) && Windual.RequestsToolbar(new[]{"--home"}) &&
            Windual.RequestsToolbar(new[]{"--show"}),"Reopening Windual from Start or a launcher restores a hidden toolbar");
        var otherModes=new[]{"--startup","--desktop","--windual","--host-only","--widgets","--frequent",
            "--settings","--music","--clipboard","--colors","--capture","--gif","--video","--unknown"};
        Expect(Array.TrueForAll(otherModes,mode=>!Windual.RequestsToolbar(new[]{mode}) &&
            !Windual.RequestsToolbar(new[]{mode,"--home"})),
            "Background launches, panels and Capture do not send a second toolbar activation");
        var config=new Settings();
        int combinations=0;
        for(int command=0;command<=0x800;command++)
        {
            bool allowed=command>=0x400 && command<0x46c || command>=0x600 && command<0x7c2;
            if(DesktopLink.Apply(config,command)!=allowed || (allowed && DesktopLink.Encode(config)!=command))
                throw new Exception("Shared preferences round trip");
            if(allowed)combinations++;
        }
        Expect(combinations==558 && !DesktopLink.Apply(config,-1) && !DesktopLink.Apply(config,DesktopLink.Exit)
            && config.Glass && config.AppRows==2 && config.Accent==4 && config.Background==4 && config.Material==2,
            "Shared colors and layout accept exactly 558 combinations and reject unrelated commands");
        Expect((int)Controller.DesktopFor(Item.Clips)==9 && (int)Controller.DesktopFor(Item.Music)==6 &&
            (int)Controller.DesktopFor(Item.Screenshot)==7 && (int)Controller.DesktopFor(Item.TopApps)==4 &&
            Controller.DesktopFor(Item.Gpu)==DesktopTool.Graphics && Controller.DesktopFor(Item.Ram)==DesktopTool.Performance &&
            Controller.DesktopFor(Item.Sound)==null,"Desktop commands match the correct toolbar groups");

        // Simulate an upgrade entirely in a fresh test folder. Never alter
        // the user's real startup folder or launch the test shortcuts.
        var temp=Path.Combine(Path.GetTempPath(),"Windual-shortcuts-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        var oldBar=Path.Combine(temp,"Hardware Bar.lnk");
        var oldWidgets=Path.Combine(temp,"Luma desktop.lnk");
        var shared=Path.Combine(temp,"Windual.lnk");
        var target=Application.ExecutablePath;
        try
        {
            Link(oldBar,Path.Combine(temp,"HardwareBar","HardwareBar.exe"),"");
            Link(oldWidgets,Path.Combine(temp,"Luma","Luma.exe"),"--startup");
            Startup.SetAt(temp,temp,target,true);
            Startup.SetAt(temp,temp,target,true);
            Expect(Startup.EnabledAt(temp,target) && !File.Exists(oldBar) && !File.Exists(oldWidgets) &&
                Directory.GetFiles(temp,"*.lnk").Length==1,"Two legacy startup entries become one verified Windual shortcut");
            Link(oldBar,target,"--different-app");
            Startup.SetAt(temp,temp,target,false);
            Expect(!File.Exists(shared) && File.Exists(oldBar),"Turning off startup keeps unrelated shortcuts");
            Link(shared,target,"--unrelated");
            bool blocked=false;
            try{Startup.SetAt(temp,temp,target,true);}catch(IOException){blocked=true;}
            Expect(blocked && !Startup.EnabledAt(temp,target) && File.Exists(shared),"A conflicting sign-in shortcut is never overwritten");
        }
        finally
        {
            File.Delete(oldBar);File.Delete(oldWidgets);File.Delete(shared);Directory.Delete(temp);
        }
    }
}
