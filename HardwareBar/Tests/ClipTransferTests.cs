using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using HardwareBar;

// The desktop and the OS clipboard are deliberately never connected to
// this port. Native messages drive the same listener as a real copy.
internal sealed class TestClipPort : IClipPort
{
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr handle,uint msg,IntPtr w,IntPtr l);
    readonly Dictionary<string,byte[]> data=new Dictionary<string,byte[]>();
    IntPtr sink;
    int reads,closes;
    public uint Sequence {get;private set;}
    public string Owner {get;private set;}
    internal int Writes,Width,Height;
    internal string Text;
    internal bool Private,HasPng;
    internal int Busy;
    internal int Closes {get{return Volatile.Read(ref closes);}}
    internal int Reads {get{return Volatile.Read(ref reads);}}
    public bool Listen(IntPtr window){sink=window;return true;}
    public void Stop(IntPtr window){sink=IntPtr.Zero;}
    public bool Open(){return Interlocked.Decrement(ref Busy)<0 && Monitor.TryEnter(data);}
    public void Close(){Monitor.Exit(data);Interlocked.Increment(ref closes);}
    public bool Offers(string format){return data.ContainsKey(format);}
    public byte[] Read(string format,int max)
    {
        byte[] value;
        if(!data.TryGetValue(format,out value) || value.Length>max)return null;
        if(!format.StartsWith("Can"))Interlocked.Increment(ref reads);
        return value;
    }
    public void Write(DataObject payload)
    {
        Writes++;Sequence++;
        Text=payload.GetText(TextDataFormat.UnicodeText);
        Private=payload.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing");
        HasPng=payload.GetDataPresent("PNG");
        if(payload.ContainsImage())
        {
            var image=payload.GetImage();
            Width=image.Width;Height=image.Height;
        }
    }
    internal void Publish(string owner,params object[] formats)
    {
        lock(data)
        {
            Owner=owner;data.Clear();
            for(int i=0;i<formats.Length;i+=2)data[(string)formats[i]]=(byte[])formats[i+1];
            Sequence++;
        }
        if(sink!=IntPtr.Zero)SendMessage(sink,0x031d,IntPtr.Zero,IntPtr.Zero);
    }
    internal void Say(string text){Publish("Notes","CF_UNICODETEXT",Unicode(text));}
    internal static byte[] Unicode(string text){return Encoding.Unicode.GetBytes(text+"\0");}
}

internal static class ClipTransferTests
{
    static void Expect(bool ok,string text)
    {
        if(!ok)throw new Exception(text);
        Console.WriteLine("PASS  "+text);
    }
    static void Pump(Func<bool> test)
    {
        var elapsed=Stopwatch.StartNew();
        while(!test() && elapsed.ElapsedMilliseconds<3000){Application.DoEvents();Thread.Sleep(3);}
        if(!test())throw new Exception("Clipboard event timeout");
        Application.DoEvents();
    }
    internal static void Run()
    {
        var source=new TestClipPort();
        using(var control=new Control())
        using(var history=new ClipHistory(source))
        {
            control.CreateControl();
            history.Configure(true,false);
            source.Say("Synthetic previous content");
            Expect(history.Enable(true) && source.Reads==0 && history.Entries.Count==0,"New clipboard listener skips pre-existing data");
            source.Busy=2;
            source.Say("First line\r\nSecond line");
            Pump(()=>history.Entries.Count==1);
            var first=history.Entries[0];
            Expect(first.Text=="First line\r\nSecond line" && source.Reads==1,"Busy clipboard retries and reads a complete multi-line original");
            foreach(string flag in new[]{"ExcludeClipboardContentFromMonitorProcessing","CanIncludeInClipboardHistory",
                "CanUploadToCloudClipboard","Clipboard Viewer Ignore","CF_HDROP","Bitwarden"})
            {
                int before=source.Closes;
                source.Publish(flag=="Bitwarden"?flag:"App",flag,new byte[4],"CF_UNICODETEXT",TestClipPort.Unicode("Excluded sample"));
                Pump(()=>source.Closes>before);
            }
            Expect(source.Reads==1 && history.Entries.Count==1,"Protected formats and password managers are skipped before reading payloads");
            source.Publish("Browser","CanIncludeInClipboardHistory",BitConverter.GetBytes(1),"CF_UNICODETEXT",TestClipPort.Unicode("424242"));
            Pump(()=>history.Entries.Count==2);
            var code=history.Entries[0];
            Expect(code.Preview(false)=="*** ***","Unlabelled browser code is masked");
            byte[] image;
            using(var b=new Bitmap(367,237))
            {
                using(var g=Graphics.FromImage(b))g.Clear(Color.RoyalBlue);
                image=ClipPicture.FromImage(b).Png;
            }
            source.Publish("Capture","PNG",image);
            Pump(()=>history.Entries.Count==3);
            var picture=history.Entries[0];
            bool ok=false;
            history.Copy(first.Id,done=>ok=done);
            Expect(ok && source.Text==first.Text && !source.Private,"Copy restores all original text and line breaks");
            history.Copy(code.Id,done=>ok=done);
            Expect(ok && source.Text==code.Text && source.Private,"Masking keeps copy usable and excludes protected re-copies from Windows history");
            ok=false;
            history.Copy(picture.Id,done=>ok=done);
            Pump(()=>ok);
            Expect(source.Width==367 && source.Height==237 && source.HasPng,"Picture copy restores full image with bitmap and PNG");
            int reads=source.Reads,closed=source.Closes;
            source.Publish("Drawing","PNG",new byte[]{1},"image/png",image);
            Pump(()=>source.Reads>=reads+2 && source.Closes>=closed+2);
            source.Say("After fallback");Pump(()=>history.Entries.Count==4);
            Expect(history.Entries[1].Id==picture.Id,"Invalid image type falls back to the next supported format");
            int writes=source.Writes;
            bool finished=false;
            history.Copy(picture.Id,done=>{ok=done;finished=true;});
            history.Clear();
            Pump(()=>finished);
            Expect(!ok && source.Writes==writes && history.Entries.Count==0,"Clear cancels pending image writes");
            source.Say("Before lock");history.Suspend(true);source.Say("During lock");
            history.Suspend(false);source.Say("After lock");
            Pump(()=>history.Entries.Count>0);
            Expect(history.Entries.Count==1 && history.Entries[0].Text=="After lock","No stale callback or lock-screen entries survive unlock");
            history.Enable(false);source.Say("Ignored");Application.DoEvents();
            Expect(history.Entries.Count==0,"Disabled history ignores clipboard notifications");
        }
    }
}
