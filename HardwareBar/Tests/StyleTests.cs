using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using HardwareBar;

internal static class StyleTests
{
    static void Expect(bool ok,string title)
    {
        if(!ok)throw new Exception(title);
        Console.WriteLine("PASS  "+title);
    }
    internal static void Run(string output)
    {
        LiquidTests.Run(output);
        var original=Theme.Current;
        var cfg=new Settings{Target="PRIVATE_DISPLAY",OutputA="PRIVATE_ENDPOINT",RememberClips=true,HideWindowsBar=true,
            ColorStyle=3,Material=1,SyncBrowser=false,SyncIme=true};
        try
        {
            var saved=Settings.ParseLines(cfg.ToLines());
            var old=Settings.ParseLines(cfg.ToLines().Take(43).ToArray());
            Expect(saved.ColorStyle==3 && saved.Material==1 && !saved.SyncBrowser && saved.SyncIme &&
                old.HideWindowsBar && old.ColorStyle==0 && old.Glass && old.Material==0 && old.SyncBrowser && old.SyncIme,
                "Upgrade preserves the original 43 settings and independent color preferences");
            var legacy=cfg.ToLines().Take(43).ToArray();
            legacy[32]="False";legacy[14]="4";legacy[15]="3";
            var custom=Settings.ParseLines(legacy);
            Expect(custom.ColorStyle==ColorStyles.Custom && !custom.Glass && custom.Background==4 && custom.Accent==3,
                "Legacy solid layouts keep the original custom choices");
            var invalid=Settings.ParseLines(cfg.ToLines().Take(43).Concat(new[]{"7","-1","bad","?"}).ToArray());
            Expect(invalid.ColorStyle==0 && invalid.Material==0 && invalid.SyncBrowser && invalid.SyncIme,
                "Invalid style values fall back safely");

            Theme.Current=cfg;
            var file=Path.Combine(output,"appearance-test-"+Guid.NewGuid().ToString("N")+".json");
            try
            {
                for(int i=1;i<=5;i++)
                for(int m=0;m<4;m++)
                {
                    cfg.ColorStyle=i;cfg.Material=m%3;cfg.Glass=m!=3;
                    cfg.SyncBrowser=(m&1)!=0;cfg.SyncIme=(m&2)!=0;
                    var json=ColorStyles.Document();
                    var profile=ColorStyles.Current;
                    if(json.IndexOf("PRIVATE",StringComparison.Ordinal)>=0 || Encoding.UTF8.GetByteCount(json)>4096 ||
                        !json.Contains("\"style\":\""+profile.Name.ToLowerInvariant()+"\"") ||
                        !json.Contains("\"syncIme\":"+(cfg.SyncIme?"true":"false")) ||
                        !json.Contains("\"syncBrowser\":"+(cfg.SyncBrowser?"true":"false")) ||
                        !json.Contains("\"material\":\""+(cfg.Glass?ColorStyles.Finishes[m]:"solid")+"\"") ||
                        !ColorStyles.Write(file,json) || File.ReadAllText(file)!=json || File.ReadAllBytes(file)[0]!='{')
                        throw new Exception("Style exchange failed");
                    if(Theme.Accent.GetBrightness()<.56 || Theme.Surface.GetBrightness()>.25 ||
                        (i==1 && (!json.Contains("#7DCCFF") || !json.Contains("#08172C"))))throw new Exception("Color contrast");
                }
                Expect(!Directory.GetFiles(output,Path.GetFileName(file)+".*.tmp").Any(),
                    "All color styles and sync targets publish a bounded UTF-8 file with no user settings");
            }
            finally{if(File.Exists(file))File.Delete(file);}
            cfg.Glass=true;cfg.ColorStyle=1;
            using(var image=new Bitmap(124,360,System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
            using(var g=Graphics.FromImage(image))
            {
                int[] alpha=new int[3];
                for(int i=0;i<3;i++)
                {
                    cfg.Material=i;g.Clear(Color.Transparent);
                    WindowsGlass.Background(g,new Rectangle(Point.Empty,image.Size),true,false,true);
                    g.Flush();alpha[i]=image.GetPixel(62,180).A;
                }
                Expect(alpha[1]<alpha[0] && alpha[0]<alpha[2] && alpha[2]<255,
                    "Clear, regular and frosted tints have increasing opacity");
            }
            if(GlassLens.Available)
            {
                foreach(float scale in new[]{.85f,1f,1.25f,1.5f,2f,3f})
                {
                    int width=(int)(250*scale),height=(int)(56*scale);
                    var p=ColorStyles.Current;
                    var b=GlassLens.Edge(width,height,14*scale,scale,p,1);
                    if(b==null || b.GetPixel(width/2,height/2).A>0 || b.GetPixel(0,0).A>0 || b.GetPixel(width/2,0).A==0 ||
                        !Object.ReferenceEquals(b,GlassLens.Edge(width,height,14*scale,scale,p,1)))
                        throw new Exception("Lens DPI or cache error");
                }
                Expect(GlassLens.Edge(int.MaxValue,2,1,1,ColorStyles.Current,1)==null &&
                    GlassLens.Edge(16,16,3,1,ColorStyles.Current,99)==null,
                    "Rust glass ABI, corners and cache work across six display scales");
            }
            else Expect(Environment.GetEnvironmentVariable("WINDUAL_REQUIRE_GLASS")!="1" &&
                GlassLens.Edge(110,40,12,1,ColorStyles.Current,0)==null,"Standalone toolbar uses a safe fallback without the DLL");
            const string cls="SystemTray.NormalButton", id="SystemTrayIcon";
            Expect(TrayOverflow.Chevron(cls,id,"Show Hidden Icons") && TrayOverflow.Chevron(cls,id,"Show Hidden Icons Hide") &&
                TrayOverflow.Chevron(cls,id,"顯示隱藏的圖示") && TrayOverflow.Chevron(cls,id,"显示隐藏的图标。") &&
                !TrayOverflow.Chevron(cls,id,"Unrelated icon") && !TrayOverflow.Chevron("Button",id,"Show Hidden Icons") &&
                !TrayOverflow.Chevron(cls,"Custom","Show Hidden Icons") && !TrayOverflow.Chevron(cls,id,null),
                "Only the named Windows chevron is eligible for invocation");
            cfg.Hidden.Add(Item.Tray);
            Expect(!new Strip(cfg.Hidden,true,BarEdge.Right,1400).Cells.Any(c=>c.Kind==Item.Tray) &&
                ToolbarGroups.Controls.Count(i=>i==Item.Tray)==1 && ToolPicker.Find(Item.Tray)==null,
                "The tray chevron is optional and belongs only to Controls");
        }
        finally{Theme.Current=original;}
    }
}
