using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using HardwareBar;

// Only generated samples. No listener, session clipboard or real vault data.
internal static class ClipTests
{
    static void Expect(bool ok,string label)
    {
        if(!ok)throw new Exception(label);
        Console.WriteLine("PASS  "+label);
    }
    static void Put(byte[] data,int at,int value){BitConverter.GetBytes(value).CopyTo(data,at);}
    static ClipPicture Picture()
    {
        using(var b=new Bitmap(320,160))
        {
            using(var g=Graphics.FromImage(b))g.Clear(Color.FromArgb(255,53,127,248));
            return ClipPicture.FromImage(b);
        }
    }
    internal static void Run()
    {
        var values=new Settings{RememberClips=true,ClipPictures=true,MaskClips=true,CaptureKeyMode=2};
        var saved=Settings.ParseLines(values.ToLines());
        var legacy=Settings.ParseLines(values.ToLines().Take(36).ToArray());
        Expect(saved.ClipPictures && saved.MaskClips && saved.RememberClips && saved.CaptureKeyMode==2 &&
            legacy.RememberClips && !legacy.ClipPictures && !legacy.MaskClips && !new Settings().RememberClips,
            "Clipboard settings round trip and existing text-only opt-in is preserved");
        Expect(ClipHistory.PrivateApp("Bitwarden") && ClipHistory.PrivateApp("BITWARDEN.exe") &&
            ClipHistory.PrivateApp("KeePassXC") && !ClipHistory.PrivateApp("chrome") && !ClipHistory.PrivateApp("BitwardenNotes"),
            "Desktop password manager owner filter");
        var plain=new ClipEntry("First line\r\nSecond line");
        var secret=new ClipEntry("Xy4!Sample");
        Expect(plain.Preview(false)=="First line Second line" && plain.Preview(true)=="*** ***" &&
            plain.Text.Contains("\r\n") && plain.Matches("SECOND",false) && !plain.Matches("second",true) &&
            !secret.Matches("Sample",false) && secret.Preview(false)=="*** ***",
            "Preview masking, exact original text and no searching hidden values");
        Expect(new[]{"456 792","8231","Example verification code","密碼範例","sample9876","api_key=sample","SampleTest!1"}.All(ClipEntry.LooksPrivate) &&
            !ClipEntry.LooksPrivate("Meeting at 13:20") && !ClipEntry.LooksPrivate("https://example.org/path/47"),
            "Code and credential hints keep ordinary sentences and links readable");
        Expect(new ClipEntry(new string('a',159)+"\U0001F30D").Preview(false).Length==159,
            "Preview truncation preserves UTF-16 pairs");
        var picture=Picture();
        var loaded=ClipPicture.ReadPng(picture.Png);
        Expect(loaded!=null && loaded.Width==320 && loaded.Height==160 && loaded.Tw==128 &&
            loaded.Th==64 && loaded.Thumb.Length==128*64*4 && loaded.Thumb[0]==248 && loaded.Thumb[3]==255,
            "PNG thumbnail is bounded and in premultiplied BGRA order");
        using(var decoded=loaded.Decode())
        using(var surface=new Bitmap(86,53))
        using(var g=Graphics.FromImage(surface))
        {
            loaded.Paint(g,new Rectangle(0,0,86,53));g.Flush();
            var formats=loaded.Formats(decoded);
            Expect(decoded.GetPixel(0,0).B==248 && surface.GetPixel(43,26).G==127 &&
                formats.GetDataPresent(DataFormats.Bitmap) && formats.GetDataPresent("PNG") &&
                formats.GetDataPresent("image/png"),"Full-size picture, thumbnail painting and paste formats");
        }
        var corrupt=(byte[])picture.Png.Clone();
        corrupt[16]=127;
        Expect(ClipPicture.ReadPng(corrupt)==null && ClipPicture.ReadPng(new byte[32])==null &&
            ClipPicture.ReadPng(new byte[80])==null,"Reject malformed or excessive PNG dimensions");
        var dib=new byte[48];Put(dib,0,40);Put(dib,4,1);Put(dib,8,2);
        dib[12]=1;dib[14]=24;dib[40]=255;dib[46]=255;
        using(var b=ClipPicture.ReadDib(dib).Decode())
            Expect(b.GetPixel(0,0).R==255 && b.GetPixel(0,1).B==255,"Bottom-up padded RGB clipboard bitmap");
        Put(dib,8,-2);dib[14]=32;
        using(var b=ClipPicture.ReadDib(dib).Decode())
            Expect(b.GetPixel(0,0).B==255 && b.GetPixel(0,0).A==255 && b.GetPixel(0,1).R==255,
                "Top-down 32-bit clipboard bitmap with unused alpha channel");
        var rgba=new byte[128];Put(rgba,0,124);Put(rgba,4,1);Put(rgba,8,1);rgba[12]=1;rgba[14]=32;
        Put(rgba,16,3);Put(rgba,40,0xff0000);Put(rgba,44,0xff00);Put(rgba,48,0xff);
        Put(rgba,52,unchecked((int)0xff000000));rgba[126]=255;rgba[127]=128;
        var alpha=ClipPicture.ReadDib(rgba);
        Expect(alpha.Thumb[2]==128 && alpha.Thumb[3]==128,"DIBV5 alpha is premultiplied for desktop previews");
        Put(dib,8,Int32.MinValue);
        Expect(ClipPicture.ReadDib(dib)==null && ClipPicture.ReadDib(rgba.Take(127).ToArray())==null &&
            ClipPicture.ReadDib(new byte[40])==null,"Reject damaged or incomplete DIB payloads");
        using(var history=new ClipHistory())
        {
            history.Remember(new ClipEntry(picture));
            Expect(history.Entries.Count==0,"Text-only mode ignores pictures");
            history.Configure(true,false);
            history.Remember(plain);history.Remember(new ClipEntry(picture));
            uint first=history.Entries[0].Id;
            history.Remember(secret);history.Remember(new ClipEntry(loaded));
            Expect(history.Entries.Count==3 && history.Entries[0].Id==first &&
                history.Entries[0].Matches("320",false),"Picture deduplication preserves stable item IDs");
            var nonce=Guid.NewGuid();var key=Guid.NewGuid();
            byte[] packet=DesktopLink.Packet(history,true,nonce,key,first,false);
            var preview=Encoding.UTF8.GetString(packet);
            Expect(packet.Length==48+3*32+picture.Thumb.Length+plain.Preview(false).Length &&
                BitConverter.ToInt32(packet,36)==3 && BitConverter.ToUInt32(packet,40)==first &&
                BitConverter.ToInt32(packet,44)==3 && !preview.Contains(secret.Text) && preview.Contains(plain.Preview(false)),
                "Desktop receives short previews and thumbnails without masked values or full pictures");
            string fixture=Environment.GetEnvironmentVariable("WINDUAL_CLIP_TEST_OUTPUT");
            if(!String.IsNullOrEmpty(fixture))File.WriteAllBytes(fixture,packet);
            history.Configure(true,true);
            Expect(!Encoding.UTF8.GetString(DesktopLink.Packet(history,true,nonce,key,0,false)).Contains("First line") &&
                DesktopLink.Packet(history,false,nonce,key,0,false).Length==48,
                "Private mode and disabled history send no text content");
            history.Configure(false,true);
            Expect(history.Entries.Count==2 && history.Entries.All(e=>e.Picture==null),"Pictures off drops existing image entries");
            history.Suspend(true);history.Remember("Ignored");
            Expect(history.Entries.Count==0,"Session lock clears history and suspends new entries");
            history.Suspend(false);history.Remember("New copy");
            history.Forget(first);
            Expect(history.Entries.Count==1 && history.Entries[0].Text=="New copy","Unlock only accepts fresh entries and stale delete is harmless");
        }
    }
}
