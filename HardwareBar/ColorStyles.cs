using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;

namespace HardwareBar
{
    internal struct StyleColors
    {
        internal string Name;
        internal Color Background,Surface,Accent,Secondary,Glow,Shade;
    }

    internal static class ColorStyles
    {
        internal const int Count=6, Custom=Count, Swatches=5;
        internal static readonly Color[] Bases=new Color[Swatches], Accents=new Color[Swatches];
        internal static readonly string[] Finishes={"regular","clear","frosted"};
        internal static readonly string[] GlassSources={"auto","afterglow","wallpaper"};
        static readonly StyleColors[] styles=Load();
        static string last;
        internal static bool Failed {get;private set;}

        static Color Read(string hex)
        {
            return Color.FromArgb(unchecked((int)0xff000000)|int.Parse(hex,NumberStyles.HexNumber,CultureInfo.InvariantCulture));
        }
        static StyleColors[] Load()
        {
            var result=new StyleColors[Count];
            using(var input=typeof(ColorStyles).Assembly.GetManifestResourceStream("HardwareBar.ColorStyles.txt"))
            {
                using(var reader=new StreamReader(input))
                {
                    for(int i=1;i<Count;i++)
                    {
                        var f=reader.ReadLine().Split(' ');
                        result[i]=new StyleColors{Name=f[0],Background=Read(f[1]),Surface=Read(f[2]),
                            Accent=Read(f[3]),Secondary=Read(f[4]),Glow=Read(f[5]),Shade=Read(f[6])};
                    }
                    var bases=reader.ReadLine().Split(' ');
                    var accents=reader.ReadLine().Split(' ');
                    for(int i=0;i<Swatches;i++){Bases[i]=Read(bases[i+1]);Accents[i]=Read(accents[i+1]);}
                }
            }
            return result;
        }
        internal static StyleColors Get(int index)
        {
            bool windows=index!=Custom;
            if(index>0 && index<styles.Length && styles[index].Name!=null)return styles[index];
            var background=windows?WindowsGlass.Base:Bases[Theme.Current.Background];
            var accent=windows?WindowsGlass.Accent:Accents[Theme.Current.Accent];
            return new StyleColors{Name=windows?"Windows":"Custom",Background=background,
                Surface=Theme.Mix(background,Color.White,windows?.112f:.074f),Accent=accent,
                Secondary=Theme.Mix(accent,Color.FromArgb(120,232,255),.6f),
                Glow=Theme.Mix(accent,Color.FromArgb(102,92,223),.47f),
                Shade=Theme.Mix(background,Color.FromArgb(78,100,158),.64f)};
        }
        internal static StyleColors Current {get{return Get(Theme.Current.ColorStyle);}}
        static string Hex(Color color){return "#"+(color.ToArgb()&0xffffff).ToString("X6",CultureInfo.InvariantCulture);}
        static string Flag(bool value){return value?"true":"false";}

        // Only enumerated values and opaque RGB colors enter this local contract.
        // Never serialize Settings, which also contains device and app preferences.
        internal static string Document()
        {
            var p=Current;
            var cfg=Theme.Current;
            return "{\"version\":1,\"style\":\""+p.Name.ToLowerInvariant()+"\",\"glass\":"+Flag(cfg.Glass)+
                ",\"transparency\":"+Flag(WindowsGlass.Transparency)+",\"material\":\""+(cfg.Glass?Finishes[cfg.Material]:"solid")+"\",\"syncBrowser\":"+Flag(cfg.SyncBrowser)+
                ",\"syncIme\":"+Flag(cfg.SyncIme)+",\"liquidGlass\":"+Flag(cfg.LiquidGlass)+
                ",\"lightTint\":"+Flag(cfg.LightTint)+",\"refraction\":"+Flag(cfg.Refraction)+
                ",\"glassSource\":\""+GlassSources[cfg.GlassSource]+"\",\"background\":\""+Hex(p.Background)+"\",\"surface\":\""+Hex(p.Surface)+
                "\",\"accent\":\""+Hex(p.Accent)+"\",\"secondary\":\""+Hex(p.Secondary)+
                "\",\"text\":\"#F1F8FF\",\"muted\":\"#B2C5D9\",\"border\":\""+Hex(Theme.Mix(p.Surface,p.Accent,.31f))+
                "\",\"glow\":\""+Hex(p.Glow)+"\",\"shade\":\""+Hex(p.Shade)+"\"}\n";
        }
        internal static bool Write(string file,string json)
        {
            string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllText(temp,json,new UTF8Encoding(false));
                if(File.Exists(file))File.Replace(temp,file,null);
                else File.Move(temp,file);
                return true;
            }
            catch(IOException){}
            catch(UnauthorizedAccessException){}
            try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}
            return false;
        }
        internal static void Publish()
        {
            string next=Document();
            if(next==last && !Failed)return;
            var path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Windual","appearance-v1.json");
            Failed=!Write(path,next);
            if(!Failed)last=next;
        }
    }
}
