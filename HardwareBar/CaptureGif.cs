using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using Imaging=System.Windows.Media.Imaging;
using Media=System.Windows.Media;

namespace HardwareBar
{
    // The capture session keeps compressed, independently decodable frames in
    // memory. A 15-second recording doesn't retain 150 uncompressed bitmaps.
    internal sealed class CaptureFrame
    {
        internal readonly byte[] Bytes;
        internal readonly int Milliseconds;
        internal CaptureFrame(byte[] bytes,int milliseconds)
        {
            Bytes=bytes;Milliseconds=milliseconds;
        }
        internal Bitmap Decode()
        {
            using(var stream=new MemoryStream(Bytes,false))
            using(var source=new Bitmap(stream))
            {
                var result=new Bitmap(source.Width,source.Height,PixelFormat.Format32bppRgb);
                using(var g=Graphics.FromImage(result))g.DrawImageUnscaled(source,0,0);
                return result;
            }
        }
    }

    internal static class CaptureGif
    {
        internal const int MaxMilliseconds=15000, Interval=100, ByteLimit=64*1024*1024;
        internal static Size OutputSize(Size source)
        {
            double scale=Math.Min(1,Math.Min(1280.0/Math.Max(source.Width,source.Height),
                Math.Sqrt(921600.0/Math.Max(1,(double)source.Width*source.Height))));
            return new Size(Math.Max(1,(int)Math.Round(source.Width*scale)),
                            Math.Max(1,(int)Math.Round(source.Height*scale)));
        }

        // Windows Imaging Component supplies adaptive palettes and LZW. Keep
        // each frame's own palette so color changes do not tint later frames.
        internal static byte[] Encode(Bitmap pixels)
        {
            var data=pixels.LockBits(new Rectangle(Point.Empty,pixels.Size),ImageLockMode.ReadOnly,
                PixelFormat.Format32bppRgb);
            try
            {
                var source=Imaging.BitmapSource.Create(pixels.Width,pixels.Height,96,96,
                    Media.PixelFormats.Bgr32,null,data.Scan0,checked(data.Stride*data.Height),data.Stride);
                var palette=new Imaging.BitmapPalette(source,256);
                var indexed=new Imaging.FormatConvertedBitmap(source,Media.PixelFormats.Indexed8,palette,0);
                var encoder=new Imaging.GifBitmapEncoder();
                encoder.Frames.Add(Imaging.BitmapFrame.Create(indexed));
                using(var stream=new MemoryStream())
                {
                    encoder.Save(stream);
                    return stream.ToArray();
                }
            }
            finally{pixels.UnlockBits(data);}
        }

        // Assemble the single-image GIFs without decoding them a second time.
        // Timing follows capture timestamps, even if the machine skips a frame.
        internal static byte[] Join(Size size,int count,Func<int,byte[]> frame,Func<int,int> duration)
        {
            if(count<1 || size.Width<=0 || size.Height<=0 || size.Width>65535 || size.Height>65535)
                throw new InvalidDataException("No frames to export.");
            using(var output=new MemoryStream())
            using(var writer=new BinaryWriter(output))
            {
                writer.Write(Encoding.ASCII.GetBytes("GIF89a"));
                writer.Write((ushort)size.Width);writer.Write((ushort)size.Height);
                writer.Write(new byte[]{0x70,0,0,0x21,0xff,11});
                writer.Write(Encoding.ASCII.GetBytes("NETSCAPE2.0"));
                writer.Write(new byte[]{3,1,0,0,0});
                int remainder=0;
                for(int i=0;i<count;i++)
                {
                    int ms=duration(i)+remainder;
                    int ticks=Math.Max(2,Math.Min(65535,(ms+5)/10));
                    remainder=ms-ticks*10;
                    writer.Write(new byte[]{0x21,0xf9,4,4});
                    writer.Write((ushort)ticks);
                    writer.Write((ushort)0);
                    WriteImage(writer,frame(i),size);
                }
                writer.Write((byte)0x3b);
                return output.ToArray();
            }
        }
        static int Number(byte[] b,int start){return b[start]|(b[start+1]<<8);}
        static int Blocks(byte[] b,int p)
        {
            while(p<b.Length)
            {
                int length=b[p++];
                if(length==0)return p;
                p+=length;
            }
            throw new InvalidDataException("Incomplete GIF frame.");
        }
        static void WriteImage(BinaryWriter writer,byte[] b,Size size)
        {
            if(b.Length<14 || b[0]!='G' || b[1]!='I' || b[2]!='F' ||
                Number(b,6)!=size.Width || Number(b,8)!=size.Height)
                throw new InvalidDataException("Unexpected GIF dimensions.");
            int palette=13,flags=b[10];
            int p=13+((flags&128)!=0 ? 6<<(flags&7):0);
            while(p<b.Length && b[p]==0x21)p=Blocks(b,p+2);
            if(p+10>=b.Length || b[p]!=0x2c || Number(b,p+1)!=0 || Number(b,p+3)!=0 ||
                Number(b,p+5)!=size.Width || Number(b,p+7)!=size.Height)
                throw new InvalidDataException("Invalid GIF image descriptor.");
            int imageFlags=b[p+9];
            writer.Write(b,p,9);p+=10;
            if((imageFlags&128)!=0){flags=imageFlags;palette=p;p+=6<<(flags&7);}
            if((flags&128)==0 || p>=b.Length)throw new InvalidDataException("Missing GIF colors.");
            writer.Write((byte)(128|(imageFlags&64)|(flags&7)));
            writer.Write(b,palette,6<<(flags&7));
            writer.Write(b,p,Blocks(b,p+1)-p);
        }
    }
}
