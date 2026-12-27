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
            return new IntPtr(1);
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
