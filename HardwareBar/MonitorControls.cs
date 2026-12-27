using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace HardwareBar
{
    internal static partial class Brightness
    {
        internal sealed class Inputs
        {
            public readonly List<byte> Codes=new List<byte>();
            public byte Current;
            string model;

            // Only a direct 60(...) entry of vcp(...) is an input declaration.
            // Ignore nested values such as E2(60) and never probe guessed codes.
            public static Inputs Parse(string text)
            {
                var inputs=new Inputs();
                string body=Group(text,"vcp");
                if(body==null)return null;
                inputs.model=Group(text,"model");
                string values=Group(body,"60");
                if(values==null)return null;
                foreach(string part in values.Split((char[])null,StringSplitOptions.RemoveEmptyEntries))
                {
                    byte code;
                    if(part.Length>2 || !byte.TryParse(part,NumberStyles.AllowHexSpecifier,
                        CultureInfo.InvariantCulture,out code) || code==0 || code==255)return null;
                    if(!inputs.Codes.Contains(code))inputs.Codes.Add(code);
                }
                return inputs.Codes.Count<2?null:inputs;
            }
            static string Group(string text,string name)
            {
                if(String.IsNullOrWhiteSpace(text))return null;
                text=text.Trim();
                if(text.StartsWith("(") && text.EndsWith(")"))text=text.Substring(1,text.Length-2);
                int i=0;
                string result=null;
                while(i<text.Length)
                {
                    while(i<text.Length && Char.IsWhiteSpace(text[i]))i++;
                    if(i==text.Length)break;
                    int start=i;
                    while(i<text.Length && text[i]!='(' && text[i]!=')' && !Char.IsWhiteSpace(text[i])) i++;
                    if(start==i)return null;
                    string token=text.Substring(start,i-start);
                    while(i<text.Length && Char.IsWhiteSpace(text[i]))i++;
                    if(i==text.Length || text[i]!='(')continue;
                    start=++i;
                    int depth=1;
                    while(i<text.Length && depth>0)
                    {
                        if(text[i]=='(')depth++;
                        if(text[i]==')')depth--;
                        i++;
                    }
                    if(depth!=0)return null;
                    if(!String.Equals(token,name,StringComparison.OrdinalIgnoreCase))continue;
                    if(result!=null)return null;
                    result=text.Substring(start,i-start-1).Trim();
                }
                return result;
            }
            public string Name(byte code)
            {
                switch(code)
                {
                    case 1:return "VGA 1";
                    case 2:return "VGA 2";
                    case 3:return "DVI 1";
                    case 4:return "DVI 2";
                    case 0x0F:return "DisplayPort 1";
                    case 0x10:return "DisplayPort 2";
                    case 0x11:return "HDMI 1";
                    case 0x12:return "HDMI 2";
                }
                // Nonstandard input numbers are model-specific.
                if(code==0x1B && model=="U2720QM")return "USB-C";
                if(code==0x13 && model=="AW2725DF")return "DisplayPort 2";
                return "Input 0x"+code.ToString("X2");
            }
        }
        internal sealed partial class Channel
        {
            const byte InputCode=0x60;
            Inputs declared;

            static bool Current(IntPtr h,out byte input)
            {
                uint type,value,max;
                input=0;
                if(!GetVCPFeatureAndVCPFeatureReply(h,InputCode,out type,out value,out max) || type!=1)return false;
                // MCCS reports the source in SL. Some Dell panels repeat it in SH.
                input=(byte)(value&255);
                return true;
            }
            public Inputs ReadInputs(Func<bool> active)
            {
                Inputs found=null;
                Access(h=>{
                    declared=null;
                    uint length;
                    if(!GetCapabilitiesStringLength(h,out length) || length<2 || length>65536 || !active())return false;
                    var bytes=new byte[length];
                    if(!CapabilitiesRequestAndCapabilitiesReply(h,bytes,length))return false;
                    var inputs=Inputs.Parse(Encoding.ASCII.GetString(bytes).TrimEnd('\0'));
                    if(inputs==null || !active() || !Current(h,out inputs.Current) ||
                        !inputs.Codes.Contains(inputs.Current))return false;
                    found=declared=inputs;
                    return true;
                },active);
                return found;
            }
            public bool SwitchInput(Inputs confirmed,byte code,Func<bool> active)
            {
                return Access(h=>{
                    byte current;
                    if(declared==null || !Object.ReferenceEquals(confirmed,declared) ||
                        !declared.Codes.Contains(code) || !Current(h,out current) ||
                        current!=confirmed.Current || code==current || !SameTarget() || !active())return false;
                    declared=null;
                    return SetVCPFeature(h,InputCode,code);
                },active);
            }
        }
        [DllImport("dxva2.dll")]
        static extern bool GetCapabilitiesStringLength(IntPtr h,out uint length);
        [DllImport("dxva2.dll",ExactSpelling=true)]
        static extern bool CapabilitiesRequestAndCapabilitiesReply(IntPtr h,[Out]byte[] data,uint length);
        [DllImport("dxva2.dll")]
        static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr h,byte code,out uint type,out uint current,out uint max);
        [DllImport("dxva2.dll")]
        static extern bool SetVCPFeature(IntPtr h,byte code,uint value);
    }
}
