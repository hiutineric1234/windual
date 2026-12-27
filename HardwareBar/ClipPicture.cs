using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace HardwareBar
{
    // Only the bounded, lossless PNG stays in history. Decoded full-size
    // bitmaps are short-lived and never written to the filesystem.
    internal sealed class ClipPicture
    {
        internal const int MaxPng=24*1024*1024, MaxDib=64*1024*1024+4096;
        internal const int ThumbWidth=128, ThumbHeight=80;
        internal readonly byte[] Png, Thumb;
        internal readonly int Width,Height,Tw,Th;
        ClipPicture(byte[] png,int width,int height,byte[] thumb,int tw,int th)
        {
            Png=png;Width=width;Height=height;Thumb=thumb;Tw=tw;Th=th;
        }
        static bool Supported(int w,int h)
        {
            return w>0 && h>0 && w<=16384 && h<=16384 && (long)w*h<=16*1024*1024;
        }
        static int NetworkInt(byte[] data,int at)
        {
            return data[at]<<24 | data[at+1]<<16 | data[at+2]<<8 | data[at+3];
        }
        static bool PngHeader(byte[] b)
        {
            return b!=null && b.Length>=33 && b.Length<=MaxPng &&
                BitConverter.ToUInt32(b,0)==0x474e5089 && BitConverter.ToUInt32(b,4)==0x0a1a0a0d &&
                NetworkInt(b,8)==13 && NetworkInt(b,12)==0x49484452 &&
                Supported(NetworkInt(b,16),NetworkInt(b,20));
        }
        internal static ClipPicture ReadPng(byte[] data)
        {
            if(!PngHeader(data))return null;
            try
            {
                using(var input=new MemoryStream(data,false))
                using(var image=Image.FromStream(input,false,true))
                {
                    if(image.Width!=NetworkInt(data,16) || image.Height!=NetworkInt(data,20))return null;
                    using(var normalized=Detach(image))return FromImage(normalized);
                }
            }
            catch(ArgumentException){return null;}
            catch(ExternalException){return null;}
            catch(OutOfMemoryException){return null;}
        }
        // Packed RGB DIBs can be bottom-up, padded to DWORDs or top-down.
        // Accept only layouts we can verify before allocating the bitmap.
        internal static ClipPicture ReadDib(byte[] b)
        {
            if(b==null || b.Length<40 || b.Length>MaxDib)return null;
            int hdr=BitConverter.ToInt32(b,0);
            if((hdr!=40 && hdr!=52 && hdr!=56 && hdr!=108 && hdr!=124) || b.Length<hdr)return null;
            int width=BitConverter.ToInt32(b,4),signed=BitConverter.ToInt32(b,8);
            if(signed==Int32.MinValue || !Supported(width,Math.Abs(signed)))return null;
            int height=Math.Abs(signed),bits=BitConverter.ToUInt16(b,14);
            int compression=BitConverter.ToInt32(b,16);
            if(BitConverter.ToUInt16(b,12)!=1 || (bits!=24 && bits!=32) ||
                BitConverter.ToUInt32(b,32)!=0 || (compression!=0 && compression!=3))return null;
            int start=hdr;
            bool alpha=false;
            if(compression==3)
            {
                if(bits!=32 || b.Length<52 || BitConverter.ToUInt32(b,40)!=0x00ff0000 ||
                   BitConverter.ToUInt32(b,44)!=0x0000ff00 || BitConverter.ToUInt32(b,48)!=0x000000ff)return null;
                if(hdr==40)start+=12;
                alpha=hdr>=56 && BitConverter.ToUInt32(b,52)==0xff000000;
            }
            int stride=(width*(bits/8)+3)&~3;
            if(start+(long)stride*height>b.Length)return null;
            // Plain BI_RGB uses padding in the fourth byte. Only honor an
            // explicit alpha mask with a populated channel.
            if(alpha)
            {
                alpha=false;
                for(int i=start+3;i<start+height*stride;i+=4)
                    if(b[i]!=0){alpha=true;break;}
            }
            using(var image=new Bitmap(width,height,PixelFormat.Format32bppArgb))
            {
                var locked=image.LockBits(new Rectangle(0,0,width,height),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
                try
                {
                    var row=new byte[width*4];
                    for(int y=0;y<height;y++)
                    {
                        int source=start+(signed>0?height-1-y:y)*stride;
                        if(bits==32)Buffer.BlockCopy(b,source,row,0,width*4);
                        else for(int x=0;x<width;x++)
                        {
                            row[x*4]=b[source+x*3];row[x*4+1]=b[source+x*3+1];row[x*4+2]=b[source+x*3+2];
                        }
                        if(!alpha)for(int x=3;x<row.Length;x+=4)row[x]=255;
                        Marshal.Copy(row,0,IntPtr.Add(locked.Scan0,y*locked.Stride),row.Length);
                    }
                }
                finally{image.UnlockBits(locked);}
                return FromImage(image);
            }
        }
        internal static ClipPicture FromImage(Image image)
        {
            int w=image.Width,h=image.Height;
            if(!Supported(w,h))return null;
            double ratio=Math.Min(1,Math.Min((double)ThumbWidth/w,(double)ThumbHeight/h));
            int tw=Math.Max(1,(int)Math.Round(w*ratio)),th=Math.Max(1,(int)Math.Round(h*ratio));
            var pixels=new byte[tw*th*4];
            using(var tile=new Bitmap(tw,th,PixelFormat.Format32bppPArgb))
            {
                using(var g=Graphics.FromImage(tile))
                using(var attr=new ImageAttributes())
                {
                    g.CompositingMode=CompositingMode.SourceCopy;
                    g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                    attr.SetWrapMode(WrapMode.TileFlipXY);
                    g.DrawImage(image,new Rectangle(0,0,tw,th),0,0,w,h,GraphicsUnit.Pixel,attr);
                }
                var bits=tile.LockBits(new Rectangle(0,0,tw,th),ImageLockMode.ReadOnly,PixelFormat.Format32bppPArgb);
                try{for(int y=0;y<th;y++)Marshal.Copy(IntPtr.Add(bits.Scan0,y*bits.Stride),pixels,y*tw*4,tw*4);}
                finally{tile.UnlockBits(bits);}
            }
            using(var stream=new MemoryStream())
            {
                image.Save(stream,ImageFormat.Png);
                if(stream.Length>MaxPng)return null;
                return new ClipPicture(stream.ToArray(),w,h,pixels,tw,th);
            }
        }
        public void Paint(Graphics g,Rectangle box)
        {
            double scale=Math.Min((double)box.Width/Tw,(double)box.Height/Th);
            int w=Math.Max(1,(int)Math.Round(Tw*scale)),h=Math.Max(1,(int)Math.Round(Th*scale));
            var handle=GCHandle.Alloc(Thumb,GCHandleType.Pinned);
            try
            {
                using(var tile=new Bitmap(Tw,Th,Tw*4,PixelFormat.Format32bppPArgb,handle.AddrOfPinnedObject()))
                    g.DrawImage(tile,new Rectangle(box.X+(box.Width-w)/2,box.Y+(box.Height-h)/2,w,h));
            }
            finally{handle.Free();}
        }
        internal Bitmap Decode()
        {
            using(var stream=new MemoryStream(Png,false))
            using(var image=Image.FromStream(stream,false,true))return Detach(image);
        }
        static Bitmap Detach(Image image)
        {
            var output=new Bitmap(image.Width,image.Height,PixelFormat.Format32bppArgb);
            try{
                using(var g=Graphics.FromImage(output)){
                    g.CompositingMode=CompositingMode.SourceCopy;
                    g.DrawImageUnscaled(image,0,0);
                }
                return output;
            }catch{output.Dispose();throw;}
        }
        internal DataObject Formats(Bitmap bitmap)
        {
            var result=new DataObject();
            result.SetImage(bitmap);
            result.SetData("PNG",false,new MemoryStream(Png,false));
            result.SetData("image/png",false,new MemoryStream(Png,false));
            return result;
        }
    }
}
