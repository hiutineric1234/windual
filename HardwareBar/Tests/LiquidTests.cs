using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;

namespace HardwareBar
{
    internal static class LiquidTests
    {
        static void Check(bool ok,string description)
        {
            if(!ok)throw new Exception(description);
            Console.WriteLine("PASS  "+description);
        }
        internal static void Run(string folder)
        {
            var original=Theme.Current;
            try
            {
                var settings=new Settings{Glass=true,LightTint=false,Refraction=false,LiquidGlass=false,PointerLight=false,GlassSource=2};
                var saved=Settings.ParseLines(settings.ToLines());
                var old=Settings.ParseLines(settings.ToLines().Take(47).ToArray());
                Check(!saved.LightTint && !saved.Refraction && !saved.LiquidGlass && !saved.PointerLight && saved.GlassSource==2 &&
                    old.LightTint && old.Refraction && old.LiquidGlass && old.PointerLight && old.GlassSource==0,
                    "Optical defaults and local pointer setting migrate independently");
                Theme.Current=saved;
                string json=ColorStyles.Document();
                Check(json.Contains("\"liquidGlass\":false") && json.Contains("\"glassSource\":\"wallpaper\"") &&
                    json.Contains("\"refraction\":false") && json.Contains("\"lightTint\":false") && !json.Contains("PointerLight") &&
                    !json.Contains("Wallpapers\\") && !json.Contains("monitor-id"),"Only material preferences cross the app boundary");
                var snap=new Wallpaper.Snapshot{Position=4,Color=0};
                snap.Pictures.Add("monitor-id-1","");
                snap.Pictures.Add("monitor-id-2","");
                var copy=Wallpaper.Snapshot.Parse(snap.Lines());
                Check(copy.Matches("") && copy.Pictures.Count==2 && copy.Position==4,"Two solid desktops have a reversible local backup");
                copy.Pictures["monitor-id-1"]=@"C:\Fixtures\星空.png";
                var mixed=Wallpaper.Snapshot.Parse(copy.Lines());
                Check(!mixed.Matches("") && mixed.Pictures["monitor-id-1"].EndsWith("星空.png") &&
                    mixed.Pictures["monitor-id-2"]=="","Per-display wallpaper paths and empty backgrounds survive a round trip");
                var point=new PointerLight();
                using(var originalIcon=new Bitmap(96,96,PixelFormat.Format32bppPArgb))
                using(var other=new Bitmap(32,32,PixelFormat.Format32bppPArgb))
                {
                    using(var g=Graphics.FromImage(originalIcon))g.Clear(Color.CornflowerBlue);
                    using(var g=Graphics.FromImage(other))g.Clear(Color.Gold);
                    var icon=new Shortcut("Test","test.exe"){Icon=(Bitmap)originalIcon.Clone()};
                    try{
                        var small=icon.SizedIcon(32);
                        var large=icon.SizedIcon(48);
                        Check(small.Width==32 && large.Width==48 && object.ReferenceEquals(icon.SizedIcon(32),small) &&
                            ShortcutIcon.SameArtwork(originalIcon,small) && !ShortcutIcon.SameArtwork(originalIcon,other),
                            "Native icon sizes stay cached across two displays without changing the window identity");
                        icon.Icon=(Bitmap)other.Clone();
                        Check(!object.ReferenceEquals(large,icon.SizedIcon(48)) && icon.SizedIcon(48).GetPixel(12,12).R==255,
                            "Changing an application icon discards the old scaled copies");
                    }finally{icon.Icon=null;}
                }
                point.Aim(100,20,true);
                int ticks=0;
                while(point.Advance(16,true) && ticks<80)ticks++;
                Check(ticks<20 && point.Level==1 && point.X==100,"Light animation settles without idle ticks");
                point.Aim(110,21,true);point.Advance(16,true);
                Check(point.X>100 && point.X<110 && point.Y>20,"Pointer moves within the same target");
                point.Aim(0,0,false);
                for(int i=0;i<24;i++)point.Advance(16,true);
                Check(point.Level==0 && !point.Advance(16,true),"Pointer leave clears the reflection");
                Theme.Current=old;
                old.Motion=0;
                Check(!PointerLight.Allowed,"Motion off disables the pointer animation");
                old.Motion=2;
                bool required=Environment.GetEnvironmentVariable("WINDUAL_REQUIRE_GLASS")=="1";
                if(!GlassLens.CanRefract)
                {
                    Check(!required,"Original Windows backdrop remains available without the v2 export");
                    return;
                }
                using(var source=new Bitmap(200,90,PixelFormat.Format32bppArgb))
                {
                    using(var g=Graphics.FromImage(source))
                    {
                        g.Clear(Theme.Surface);
                        using(var line=new Pen(Color.DeepSkyBlue,8))g.DrawLine(line,10,90,184,0);
                    }
                    var colors=ColorStyles.Current;
                    var hashes=new HashSet<long>();
                    for(int flags=0;flags<=3;flags++)
                    {
                        using(var tile=GlassLens.Tile(source,new Rectangle(7,10,164,62),14,1.25f,colors,0,flags,175))
                        {
                            if(tile==null || tile.GetPixel(82,31).A!=175 || tile.GetPixel(0,0).A!=0)
                                throw new Exception("Liquid alpha");
                            long hash=17;
                            for(int y=0;y<62;y+=3)for(int x=0;x<164;x+=5)
                                hash=unchecked(hash*31+tile.GetPixel(x,y).ToArgb());
                            hashes.Add(hash);
                        }
                    }
                    Check(hashes.Count==4 &&
                        GlassLens.Tile(source,new Rectangle(-2,10,164,62),14,1,colors,0,3,200)==null &&
                        GlassLens.Tile(source,new Rectangle(169,0,40,30),14,1,colors,0,3,200)==null &&
                        GlassLens.Tile(source,new Rectangle(1,2,35,39),14,1,colors,0,4,200)==null,
                        "Rust v2 uses the actual artwork, switches, alpha and checked physical bounds");
                }
                if(!WindowsGlass.Transparency)return;
                TestDirtyRectangles();
                if(!GlassLens.CanOverlay){
                    Check(!required,"Windows glass is available with an older renderer");
                    return;
                }
                var size=new Size(82,1440);
                using(var bare=GlassLens.Layer(size,0,.85f,ColorStyles.Current,0,3,Color.FromArgb(14,18,27),96,49))
                {
                    Check(bare!=null && bare.Size==size && bare.GetPixel(41,720).A<140 &&
                        bare.GetPixel(41,720).A>70 && bare.GetPixel(1,720).A>bare.GetPixel(41,720).A &&
                        GlassLens.Layer(size,0,1f,ColorStyles.Current,0,8,Color.Black,128,80)==null,
                        "Full-resolution toolbar glass has a translucent centre and no wallpaper input");
                }
                TestPhysicalBounds();
                Render(folder,old);
            }
            finally{Theme.Current=original;}
        }
        static void TestPhysicalBounds()
        {
            const float scale=1.5f*.85f;
            // At this zoom the AppBar is 123px wide, but its transformed
            // layout rectangle ends at pixel 122. Dirty clips must not affect
            // the origin, size or sampling of the glass.
            foreach(bool vertical in new[]{true,false})
            {
                var physical=vertical?new Size(123,2160):new Size(2160,123);
                var logical=vertical?new Size(96,1694):new Size(1694,96);
                var edge=vertical?new Point(122,363):new Point(363,122);
                using(var owner=new System.Windows.Forms.Control{ClientSize=physical})
                using(var texture=new LiquidGlass(owner))
                using(var frame=new Bitmap(physical.Width,physical.Height,PixelFormat.Format32bppPArgb))
                using(var g=Graphics.FromImage(frame))
                {
                    g.SetClip(new Rectangle(edge.X-2,edge.Y-2,3,3));
                    g.ScaleTransform(scale,scale);
                    if(!texture.Draw(g,new Rectangle(Point.Empty,logical),Rectangle.Empty,
                        Rectangle.Empty,scale,LiquidGlass.Kind.Dock,vertical))throw new Exception("Missing physical overlay");
                    g.Flush();
                    if(frame.GetPixel(edge.X,edge.Y).A==0 || frame.GetPixel(5,5).A!=0)
                        throw new Exception("Fractional DPI glass bounds");
                }
            }
            Check(true,"Fractional DPI covers the last physical pixel of a 4K bar under partial repaint");
        }
        static void TestDirtyRectangles()
        {
            using(var frame=new GlassBuffer())
            using(var pixels=new Bitmap(320,180,PixelFormat.Format32bppPArgb))
            using(var target=Graphics.FromImage(pixels))
            {
                // Only exercise the alpha path on our memory DC. Do not apply
                // DWM attributes or paint over an interactive desktop.
                typeof(GlassBuffer).GetField("native",System.Reflection.BindingFlags.NonPublic|
                    System.Reflection.BindingFlags.Instance).SetValue(frame,true);
                frame.Draw(target,pixels.Size,true,(g,alpha)=>g.FillRectangle(Brushes.Navy,0,0,320,180));
                var box=new Rectangle(173,62,67,39);
                frame.Draw(target,pixels.Size,true,(g,alpha)=>{
                    g.FillRectangle(Brushes.Coral,0,0,320,180);
                    g.FillRectangle(Brushes.Ivory,183,63,7,4);
                },box);
                target.Flush();
                Check(pixels.GetPixel(172,72).B==128 && pixels.GetPixel(174,72).G==127 &&
                    pixels.GetPixel(183,63).B==240 && pixels.GetPixel(183,100).G==127 &&
                    pixels.GetPixel(183,101).B==128 && pixels.GetPixel(240,83).B==128,
                    "A dirty rectangle updates the right native pixels and leaves its neighbours unchanged");
            }
        }
        static void Render(string folder,Settings cfg)
        {
            var data=new Reading{Cpu=25,Ram=16.4,Total=32,Gpu=13,Heat=46,Down=861511,Up=180021,Level=61};
            var pins=ToolPicker.All.Select(t=>new Shortcut(t.Kind)).ToList();
            foreach(var edge in new[]{BarEdge.Right,BarEdge.Top,BarEdge.Left})
            foreach(float factor in new[]{.85f,1f,1.25f,1.5f})
            {
                int span=edge==BarEdge.Top?1960:factor==.85f?1694:1590;
                var strip=new Strip(cfg.Hidden,true,edge,span,BarAlignment.Split,pins,true);
                var cell=strip.Cells.First(c=>c.Kind==Item.Sound);
                var light=new PointerLight();
                light.Aim(cell.X+cell.W*.5f,cell.Y+cell.H*.5f,true);
                for(int i=0;i<25;i++)light.Advance(16,true);
                using(var texture=new LiquidGlass(null))
                using(var bitmap=new Bitmap((int)Math.Round(strip.Width*factor),(int)Math.Round(strip.LogicalHeight*factor),PixelFormat.Format32bppPArgb))
                using(var g=Graphics.FromImage(bitmap))
                {
                    if(!texture.Draw(g,new Rectangle(Point.Empty,bitmap.Size),Rectangle.Empty,Rectangle.Empty,factor,LiquidGlass.Kind.Dock,strip.Vertical))
                        throw new Exception("Optics fallback in native toolbar test");
                    g.Clear(Color.FromArgb(16,14,25));
                    strip.Draw(g,data,factor,Item.Sound,glassBuffer:true,texture:texture,pointer:light);
                    g.Flush();
                    if(strip.Hit(light.X,light.Y)!=Item.Sound)throw new Exception("Light must not move the target");
                    if(PointerLight.Allowed)
                    {
                        int x=strip.Vertical?1:(int)(light.X*factor);
                        int y=strip.Vertical?(int)(light.Y*factor):1;
                        var lit=bitmap.GetPixel(x,y);
                        using(var dark=new Bitmap(bitmap.Width,bitmap.Height,bitmap.PixelFormat))
                        using(var check=Graphics.FromImage(dark))
                        {
                            check.Clear(Color.FromArgb(16,14,25));
                            strip.Draw(check,data,factor,Item.Sound,glassBuffer:true,texture:texture);
                            check.Flush();
                            if(lit.GetBrightness()<=dark.GetPixel(x,y).GetBrightness()+.02f)
                                throw new Exception("The reflection must follow the pointer at "+edge+" "+factor);
                            int ox=strip.Vertical?1:6,oy=strip.Vertical?6:1;
                            if(bitmap.GetPixel(ox,oy)!=dark.GetPixel(ox,oy))throw new Exception("Pointer light leaked outside its band");
                        }
                    }
                    if(factor==1 || factor==.85f)bitmap.Save(Path.Combine(folder,"Liquid-"+edge+"-"+(int)(100*factor)+".png"),ImageFormat.Png);
                }
            }
            Check(true,"Top, left and right glass strips retain hit targets and local reflections at 85%, 100%, 125% and 150%");
            var area=new Rectangle(-780,-1440,2478,1440);
            var bar=new Rectangle(area.Right,area.Top,82,1440);
            var anchor=new PanelAnchor(bar,new Rectangle(bar.Left,-730,82,35),BarEdge.Right,area,1.5f);
            using(var features=new BarTools(cfg))
            using(var window=new Flyout(anchor,Item.Appearance,()=>data,true,pins,IntPtr.Zero,features))
                window.DrawGlassSamples(folder);
            Check(true,"Real appearance views render with native Liquid Glass and preview");
        }
    }
    internal sealed partial class Flyout
    {
        internal void DrawGlassSamples(string folder)
        {
            foreach(string page in new[]{"Colors","Glass","Effects"})
            {
                glassPage=page=="Glass";effectsPage=page=="Effects";
                Build();
                using(var image=new Bitmap(Width,Height,PixelFormat.Format32bppPArgb))
                using(var g=Graphics.FromImage(image))
                {
                    g.Clear(Color.FromArgb(18,16,30));
                    PaintPanel(g,true);g.Flush();
                    image.Save(Path.Combine(folder,"Liquid-"+page+".png"),ImageFormat.Png);
                }
            }
        }
    }
}
