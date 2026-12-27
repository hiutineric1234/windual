using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace HardwareBar
{
    // Only this boundary touches the system clipboard. Tests exercise the
    // real event handling and format selection using an in-memory port.
    internal interface IClipPort
    {
        uint Sequence {get;}
        bool Listen(IntPtr window);
        void Stop(IntPtr window);
        bool Open();
        void Close();
        bool Offers(string name);
        string Owner {get;}
        byte[] Read(string name,int limit);
        void Write(DataObject payload);
    }

    internal sealed class WindowsClipPort : IClipPort
    {
        [DllImport("user32.dll")] static extern bool AddClipboardFormatListener(IntPtr window);
        [DllImport("user32.dll")] static extern bool RemoveClipboardFormatListener(IntPtr window);
        [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr owner);
        [DllImport("user32.dll")] static extern bool CloseClipboard();
        [DllImport("user32.dll")] static extern bool IsClipboardFormatAvailable(uint format);
        [DllImport("user32.dll")] static extern IntPtr GetClipboardData(uint format);
        [DllImport("user32.dll")] static extern IntPtr GetClipboardOwner();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out int process);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern uint RegisterClipboardFormat(string name);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr data);
        [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr data);
        [DllImport("kernel32.dll")] static extern UIntPtr GlobalSize(IntPtr data);
        public uint Sequence {get{return GetClipboardSequenceNumber();}}
        public bool Listen(IntPtr window){return AddClipboardFormatListener(window);}
        public void Stop(IntPtr window){RemoveClipboardFormatListener(window);}
        public bool Open(){return OpenClipboard(IntPtr.Zero);}
        public void Close(){CloseClipboard();}
        public bool Offers(string name){return IsClipboardFormatAvailable(Format(name));}
        public void Write(DataObject payload){Clipboard.SetDataObject(payload,true,4,20);}
        public string Owner
        {
            get
            {
                int pid;
                var window=GetClipboardOwner();
                if(window==IntPtr.Zero || GetWindowThreadProcessId(window,out pid)==0 || pid<=0)return "";
                using(var app=Process.GetProcessById(pid))return app.ProcessName;
            }
        }
        static uint Format(string name)
        {
            switch(name)
            {
                case "CF_HDROP":return 15;
                case "CF_UNICODETEXT":return 13;
                case "CF_DIBV5":return 17;
                case "CF_DIB":return 8;
                default:return RegisterClipboardFormat(name);
            }
        }
        public byte[] Read(string name,int limit)
        {
            uint format=Format(name);
            if(!IsClipboardFormatAvailable(format))return null;
            var data=GetClipboardData(format);
            if(data==IntPtr.Zero)return null;
            ulong n=GlobalSize(data).ToUInt64();
            if(n==0 || n>(ulong)limit)return null;
            var p=GlobalLock(data);
            if(p==IntPtr.Zero)return null;
            try
            {
                var bytes=new byte[(int)n];
                Marshal.Copy(p,bytes,0,bytes.Length);
                return bytes;
            }
            finally{GlobalUnlock(data);}
        }
    }
}
