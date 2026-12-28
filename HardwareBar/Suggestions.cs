using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace HardwareBar
{
    internal sealed partial class DesktopLink
    {
        const int SuggestPacket=0x57444631, SuggestRequest=0x610;
        const int SelectionPacket=0x57444632,SelectionReady=0x511,SelectionRequest=0x1611;
        internal Action<string> OpenFrequent;
        internal Func<string[],int> AvailableApps;
        IntPtr selecting;
        string selection;
        IntPtr requesting;
        int nextRequest,expires;
        static readonly string[] NoNames=new string[0];
        string[] names=NoNames;

        internal string[] Suggest(bool enabled)
        {
            IntPtr peer=enabled && !disposed?DesktopWindow:IntPtr.Zero;
            int now=Environment.TickCount;
            if(requesting!=peer || unchecked(now-expires)>=0)names=NoNames;
            if(peer==IntPtr.Zero){requesting=IntPtr.Zero;return NoNames;}
            if(requesting!=peer || unchecked(now-nextRequest)>=0)
            {
                requesting=Companion(peer) && PostCommand(peer,ToDesktop,Handle,new IntPtr(SuggestRequest))?
                    peer:IntPtr.Zero;
                if(requesting==IntPtr.Zero)names=NoNames;
                nextRequest=unchecked(now+2500);
            }
            return names;
        }
        IntPtr ReceiveSuggestions(IntPtr peer,Buffer packet)
        {
            if(requesting==IntPtr.Zero || requesting!=peer || packet.Size<1 || packet.Size>7713 ||
                packet.Data==IntPtr.Zero)return IntPtr.Zero;
            byte[] raw=new byte[packet.Size];
            Marshal.Copy(packet.Data,raw,0,raw.Length);
            var result=DecodeSuggestions(raw);
            if(result==null)return IntPtr.Zero;
            expires=unchecked(Environment.TickCount+6500);
            names=result;
            // A valid mask reports only which of the ranked names the host
            // can open. A legacy host returns 1, as does an unfinished index.
            int mask=AvailableApps==null?-1:AvailableApps(result);
            return new IntPtr(mask<0?1:0x10000|(mask&0xffff));
        }
        // The initial notification carries no app identifier. Read a single
        // pending click back from the verified sibling. Only accept its
        // reply during that call, and never run anything in the window proc.
        void ReadSelection(IntPtr peer)
        {
            if(disposed || selecting!=IntPtr.Zero || !Companion(peer))return;
            IntPtr ok;
            string name=null;
            selecting=peer;selection=null;
            try
            {
                // Allow the nested WM_COPYDATA reply while waiting.
                if(SendCommand(peer,ToDesktop,Handle,new IntPtr(SelectionRequest),2,350,out ok)!=IntPtr.Zero &&
                    ok==new IntPtr(1))name=selection;
            }
            finally{selecting=IntPtr.Zero;selection=null;}
            if(!disposed && name!=null && OpenFrequent!=null)OpenFrequent(name);
        }
        IntPtr ReceiveSelection(IntPtr peer,Buffer packet)
        {
            if(selecting==IntPtr.Zero || selecting!=peer || selection!=null || packet.Size<4 ||
                packet.Size>483 || packet.Data==IntPtr.Zero)return IntPtr.Zero;
            var bytes=new byte[packet.Size];
            Marshal.Copy(packet.Data,bytes,0,bytes.Length);
            var parsed=DecodeSuggestions(bytes);
            if(parsed==null || parsed.Length!=1)return IntPtr.Zero;
            selection=parsed[0];return new IntPtr(1);
        }
        // Display names only. The host resolves these against its own set
        // of known local apps. Never run a string received from the desktop.
        internal static string[] DecodeSuggestions(byte[] data)
        {
            if(data==null || data.Length<1 || data.Length>7713 || data[0]>16)return null;
            try
            {
                var utf=new UTF8Encoding(false,true);
                using(var reader=new BinaryReader(new MemoryStream(data,false)))
                {
                    var list=new List<string>();
                    int entries=reader.ReadByte();
                    for(int i=0;i<entries;i++)
                    {
                        int length=reader.ReadUInt16();
                        if(length<1 || length>480)return null;
                        var raw=reader.ReadBytes(length);
                        if(raw.Length!=length)return null;
                        string name=utf.GetString(raw);
                        if(String.IsNullOrWhiteSpace(name) || name=="." || name==".." ||
                            name.IndexOfAny(Path.GetInvalidFileNameChars())!=-1)return null;
                        foreach(char c in name)if(Char.IsControl(c))return null;
                        list.Add(name);
                    }
                    return reader.BaseStream.Position==data.Length?list.ToArray():null;
                }
            }catch(EndOfStreamException){return null;}
            catch(DecoderFallbackException){return null;}
        }
    }
}
