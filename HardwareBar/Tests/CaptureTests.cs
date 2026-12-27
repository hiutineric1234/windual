using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using System.Collections.Generic;
using HardwareBar;
using ImageDecoder=System.Windows.Media.Imaging;

internal static class CaptureTests
{
    static void Check(bool ok,string name)
    {
        if(!ok)throw new InvalidOperationException(name);
        Console.WriteLine("PASS  "+name);
    }
    static Bitmap Sample(int frame)
    {
        var bitmap=new Bitmap(690,306,PixelFormat.Format32bppRgb);
        using(var g=Graphics.FromImage(bitmap))
        using(var title=new Font("Segoe UI Semibold",22,GraphicsUnit.Pixel))
        using(var font=new Font("Segoe UI",15,GraphicsUnit.Pixel))
        using(var big=new Font("Segoe UI Semibold",34,GraphicsUnit.Pixel))
        {
            g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Color.FromArgb(32,31,46));
            g.DrawString("Performance",title,Brushes.White,28,20);
            g.DrawString("Last 60 seconds",font,Brushes.Lavender,535,26);
            for(int j=0;j<3;j++)
            {
                int x=28+j*216;
                CaptureChrome.Box(g,new Rectangle(x,72,201,204),Color.FromArgb(46,44,64),15);
                g.DrawString(new[]{"CPU","Memory","GPU"}[j],font,Brushes.Lavender,x+15,88);
                var color=new[]{Color.FromArgb(175,148,248),Color.FromArgb(105,208,211),Color.FromArgb(240,185,117)}[j];
                using(var pen=new Pen(color,2.5f))
                using(var brush=new SolidBrush(color))
                {
                    g.DrawString((new[]{25,61,12}[j]+frame*2)+"%",big,brush,x+14,114);
                    for(int k=0;k<3;k++)g.DrawLine(Pens.DimGray,x+18,184+k*32,x+181,184+k*32);
                    var points=Enumerable.Range(0,44).Select(i=>new PointF(x+18+3.8f*i,
                        221-12*j+(float)(11*Math.Cos(j+i*.48+frame)+7*Math.Sin(j+i*1.85)))).ToArray();
                    g.DrawLines(pen,points);
                }
            }
            if(frame>=0)g.FillRectangle(frame==0?Brushes.Green:Brushes.Orange,0,0,10,10);
        }
        return bitmap;
    }
    static void ShowPreview(CaptureDocument doc,string output,string file)
    {
        using(var editor=new CaptureEditor(doc,Screen.PrimaryScreen,""))
        using(var image=new Bitmap(editor.ClientSize.Width,editor.ClientSize.Height))
        using(var canvas=Graphics.FromImage(image))
        {
            var draw=typeof(CaptureEditor).GetMethod("OnPaint",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
            draw.Invoke(editor,new object[]{new PaintEventArgs(canvas,editor.ClientRectangle)});
            image.Save(Path.Combine(output,file),ImageFormat.Png);
        }
    }
    internal static void Run(string output)
    {
        var root=Path.GetFullPath(output);
        Check(Windual.CapturePath(Path.Combine(root,"HardwareBar"))==Path.Combine(root,"Capture","WindualCapture.exe") &&
            !Windual.LaunchCapture("--unknown"),"Toolbar resolves the bundled Capture app and limits launch modes");
        Check(Windual.CaptureMode("--video") && Windual.CaptureMode("--capture") && Windual.CaptureMode("--gif")
            && !Windual.CaptureMode("--video --record") && !Windual.CaptureMode("--record"),
            "Toolbar video command opens a selector and disallows automatic recording");
        var shortcut=new Settings{CaptureKeyMode=1};
        int print=(int)Keys.PrintScreen<<16;
        Check(CaptureKey.Matches(1,0x4971,print) && CaptureKey.Matches(2,0x4972,print|2) &&
            !CaptureKey.Matches(1,0x4971,print|2) && !CaptureKey.Matches(0,0x4970,print) &&
            !CaptureKey.Matches(1,0x4971,(int)Keys.S<<16) && !CaptureKey.Matches(1,0x4972,print),
            "Only the active Print Screen combination reaches the chooser");
        Check(CaptureKey.Conflicts(1,new[]{Keys.PrintScreen}) &&
            CaptureKey.Conflicts(2,new[]{Keys.LControlKey,Keys.PrintScreen}) &&
            !CaptureKey.Conflicts(1,new[]{Keys.LShiftKey,Keys.PrintScreen}) &&
            !CaptureKey.Conflicts(2,new[]{Keys.PrintScreen}) &&
            !CaptureKey.Conflicts(1,null) && !CaptureKey.Conflicts(0,new[]{Keys.PrintScreen}),
            "PicPick only borrows a matching Windual shortcut");
        Check(Settings.ParseLines(shortcut.ToLines()).CaptureKeyMode==1 &&
            Settings.ParseLines(shortcut.ToLines().Take(35).ToArray()).CaptureKeyMode==0 &&
            Settings.ParseLines(shortcut.ToLines().Take(35).Concat(new[]{"4"}).ToArray()).CaptureKeyMode==0,
            "Capture shortcut round trip, older layouts and invalid modes");
        var suffix="_Check_"+Guid.NewGuid().ToString("N");
        using(var listener=new DesktopCapture(suffix))
        using(var launcher=new DesktopCapture(suffix))
        using(var result=new AutoResetEvent(false))
        {
            bool video=true;
            Check(!launcher.Request(new[]{"--settings"}) && !launcher.Request(new[]{"--gif-test"}),
                "Other commands leave Capture idle");
            launcher.Request(new[]{"--capture"});
            listener.Listen(mode=>{video=mode;result.Set();});
            Check(result.WaitOne(2500) && !video,"A cold start keeps the requested screenshot mode");
            launcher.Request(new[]{"--gif"});
            Check(result.WaitOne(2500) && video,"The desktop GIF request reaches the existing selector");
            using(var signal=EventWaitHandle.OpenExisting(@"Local\Windual_Screenshot_1"+suffix))
                signal.Set();
            Check(result.WaitOne(2500) && !video && !result.WaitOne(50),"Repeated desktop clicks deliver one command each");
        }
        Check(CaptureSelection.Selection(new Point(21,54),new Point(-20,15),new Size(128,64))==
            new Rectangle(0,15,21,39),"Reverse drag is clamped to the selected monitor");
        var work=new Rectangle(-780,-1440,2478,1440);
        var region=new Rectangle(-778,-586,850,580);
        var hud=CaptureRecorder.Place(region,work,new Size(368,56));
        Check(work.Contains(hud) && !region.IntersectsWith(hud),"Recording controls fit on an upper monitor");
        Check(CaptureGif.OutputSize(new Size(2560,1440))==new Size(1280,720) &&
            CaptureGif.OutputSize(new Size(700,1200))==new Size(700,1200),"GIF size limits never upscale a selection");
        var cfg=new Settings{WindualCapture=false,UsePicPick=true};
        Check(!Settings.ParseLines(cfg.ToLines()).WindualCapture && Settings.ParseLines(cfg.ToLines()).UsePicPick &&
            Settings.ParseLines(cfg.ToLines().Take(33).ToArray()).WindualCapture,"Camera preferences and legacy layouts");
        var redaction=new CaptureEdit{Tool=CaptureTool.Cover,Start=new PointF(45,38),End=new PointF(85,81)};
        var crop=new CaptureEdit{Tool=CaptureTool.Crop,Start=new Point(149,141),End=new Point(21,23)};
        using(var still=new CaptureDocument(Sample(-1)))
        {
            var arrow=new CaptureEdit{Tool=CaptureTool.Arrow,Start=new Point(196,109),End=new Point(144,142),
                Color=Color.FromArgb(255,83,112),Width=5};
            still.Apply(arrow);still.Apply(redaction);still.Apply(crop);
            using(var result=still.Render(0))
            {
                Check(result.Width==128 && result.Height==118 && result.GetPixel(38,31).ToArgb()==Color.Black.ToArgb(),
                    "Redaction is opaque and stays aligned after cropping");
                var copy=CaptureOutput.Picture(result);
                Check(copy.ContainsImage() && copy.GetDataPresent("PNG") && copy.GetDataPresent("image/png"),
                    "Screenshot has bitmap and PNG clipboard formats without writing to the clipboard");
            }
            var bytes=still.Export();
            using(var stream=new MemoryStream(bytes))
            using(var png=new Bitmap(stream))
                Check(png.RawFormat.Guid==ImageFormat.Png.Guid && png.Size==still.Crop.Size,"PNG export retains original pixels");
            still.Undo();still.Undo();still.Redo();still.Undo();
            Check(still.Crop.Size==still.Size && still.CanRedo,"Non-destructive undo and redo");
            ShowPreview(still,output,"CaptureScreenshot.png");
        }
        var frames=new List<CaptureFrame>();
        for(int i=0;i<4;i++)using(var image=Sample(i))frames.Add(new CaptureFrame(CaptureGif.Encode(image),i*120));
        using(var video=new CaptureDocument(new Size(690,306),frames,480))
        {
            byte[] gif=video.Export();
            Check(System.Text.Encoding.ASCII.GetString(gif,0,32).Contains("NETSCAPE2.0") && gif[gif.Length-1]==59,
                "GIF has its loop instruction and trailer");
            using(var stream=new MemoryStream(gif))
            {
                var decoder=new ImageDecoder.GifBitmapDecoder(stream,ImageDecoder.BitmapCreateOptions.PreservePixelFormat,ImageDecoder.BitmapCacheOption.OnLoad);
                Check(decoder.Frames.Count==4 && Convert.ToInt32(((ImageDecoder.BitmapMetadata)decoder.Frames[2].Metadata)
                    .GetQuery("/grctlext/Delay"))==12,"Animated GIF decodes with correct frame count and delay");
                stream.Position=0;
                using(var image=new Bitmap(stream))
                {
                    bool green=image.GetPixel(3,3).G>100;
                    image.SelectActiveFrame(FrameDimension.Time,1);
                    Check(green && image.GetPixel(3,3).R>200,"Frame palettes preserve colors as content changes");
                }
            }
            var data=CaptureOutput.Animation(Path.Combine(output,"test.gif"),gif);
            Check(data.ContainsFileDropList() && data.GetDataPresent("GIF") && data.GetDataPresent("image/gif"),
                "GIF copy exposes a file and animated clipboard formats");
            video.Apply(new CaptureEdit{Tool=CaptureTool.Trim,In=1,Out=2});
            video.Apply(redaction);video.Apply(crop);
            using(var stream=new MemoryStream(video.Export()))
            using(var image=new Bitmap(stream))
            {
                Check(image.GetFrameCount(FrameDimension.Time)==2 && image.Size==new Size(128,118),
                    "Trimming and cropping apply to the entire animation");
                for(int i=0;i<2;i++)
                {
                    image.SelectActiveFrame(FrameDimension.Time,i);
                    Check(image.GetPixel(38,31).R<5,"Covered content is absent in exported GIF frame "+i);
                }
            }
            video.Undo();video.Undo();video.Undo();
            ShowPreview(video,output,"CaptureGif.png");
        }
    }
}
