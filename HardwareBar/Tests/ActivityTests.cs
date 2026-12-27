using HardwareBar;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

internal static class ActivityTests
{
    static void Check(bool ok,string name)
    {
        if(!ok)throw new Exception(name);
        Console.WriteLine("PASS  "+name);
    }
    internal static void Run(string output)
    {
        var work=new Rectangle(-780,-1440,2478,1440);
        foreach(var point in new[]{new Point(1690,-42),new Point(1737,-71),new Point(-760,-1422),new Point(-760,-5)})
        {
            var size=new Size(225,474);
            Check(work.Contains(new Rectangle(BarMenuRenderer.MenuPosition(point,size,work),size)),
                "Settings and camera menus stay on the originating stacked monitor");
        }
        var groups=new Dictionary<string,AppLoad>(StringComparer.OrdinalIgnoreCase);
        AppSampler.Merge(groups,AppSampler.Group("chrome:125",125),5,2048);
        var chrome=AppSampler.Merge(groups,AppSampler.Group("Chrome#1",124),6,1024);
        AppSampler.AddEngine(chrome,"3D",20);
        AppSampler.AddEngine(chrome,"3D",5);
        AppSampler.AddEngine(chrome,"Copy",10);
        Check(groups.Count==1 && chrome.Count==2 && chrome.Cpu==11 && chrome.Memory==3072 && chrome.Gpu==25,
            "Top apps groups executable instances and combines shares per GPU engine");
        AppSampler.Merge(groups,"Luma",1,1024);
        AppSampler.Merge(groups,"Windual",2,2048);
        var combined=AppSampler.Merge(groups,"WindualCapture",3,3072);
        Check(groups.Count==2 && combined.Caption=="Windual" && combined.Count==3 &&
            combined.Cpu==6 && combined.Memory==6144,"Top apps reports combined Windual usage");
        var reader=new AppSampler();
        var initial=reader.Read(null);
        Thread.Sleep(280);
        var next=reader.Read(new GpuShare[0]);
        Check(initial.Count>0 && initial.All(r=>double.IsNaN(r.Cpu)) && next.Any(r=>r.Memory>0 && r.Count>=1) &&
            next.All(r=>r.Cpu>=0 && r.Cpu<=100),"Per-app Windows counters warm up and stay in range");
        var saved=new Settings{AppRows=2};
        Check(Settings.ParseLines(saved.ToLines()).AppRows==2 && Settings.ParseLines(saved.ToLines().Take(34).ToArray()).AppRows==1,
            "Top app count survives restart and defaults to five for older layouts");
        using(var features=new BarTools(new Settings()))
        {
            var anchor=new PanelAnchor(new Rectangle(1698,-1440,82,1440),new Rectangle(1698,-1340,82,30),
                BarEdge.Right,new Rectangle(-780,-1440,2478,1440),1);
            using(var panel=new Flyout(anchor,Item.Cpu,()=>new Reading(),true,new List<HardwareBar.Shortcut>(),IntPtr.Zero,features))
            {
                panel.RankFixture(output);
                Check(panel.Text=="Top apps" && panel.Bottom<=0 && panel.Right<=1698,"Top apps stays on the selected display");
            }
            string suffix="_Check_"+Guid.NewGuid().ToString("N");
            bool panelOpened=false;
            using(var bridge=new DesktopPlayer(features,()=>panelOpened=true,suffix))
            using(var map=MemoryMappedFile.OpenExisting(@"Local\Windual_Music_1"+suffix))
            using(var v=map.CreateViewAccessor())
            {
                Check(v.ReadInt32(0)==0x574d5531 && v.ReadInt32(12)==0,"Player bridge is local and idle initially");
                v.Write(8,4);
                bridge.Poll();
                Check(!panelOpened,"Inactive widget cannot request a playback action");
            }
        }
    }
}
namespace HardwareBar
{
    internal sealed partial class Flyout
    {
        internal void RankFixture(string output)
        {
            if(!parts.Any(p=>p.Hint!=null && p.Hint.StartsWith("Top apps")))
                throw new Exception("App rankings are missing from the processor panel");
            Navigate(Item.TopApps);
            appSort=0;appUsage=new List<AppLoad>();
            for(int i=0;i<5;i++)appUsage.Add(new AppLoad{
                Name=new[]{"Browser","Studio","Files","Music","Terminal"}[i],Count=5-i,
                Cpu=new[]{23.5,12.4,8.3,6.5,1.5}[i],Memory=1048576*(890-106*i),Gpu=13-i*2.5});
            Build();
            using(var image=new Bitmap(Width,Height))
            {
                DrawToBitmap(image,ClientRectangle);
                image.Save(Path.Combine(output,"TopApps.png"),ImageFormat.Png);
            }
        }
    }
}
