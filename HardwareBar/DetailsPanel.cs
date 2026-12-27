using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace HardwareBar
{
    internal sealed partial class Flyout
    {
        List<Tuple<string,long,long>> storage;
        static List<Tuple<string,long,long>> FreeSpace()
        {
            var result=new List<Tuple<string,long,long>>();
            foreach(var d in DriveInfo.GetDrives())
            {
                try
                {
                    if(d.DriveType==DriveType.Fixed && d.IsReady)
                        result.Add(Tuple.Create(d.Name,d.TotalSize-d.TotalFreeSpace,d.TotalSize));
                }catch(IOException){}catch(UnauthorizedAccessException){}
            }
            return result;
        }
        void Meter(string name,double used,double total,string value,Color color)
        {
            Block(67,(g,r,h)=>{
                Fill(g,r,10,Card);
                Label(g,name,new Rectangle(r.X+14,r.Y+3,138,38),14,Ink);
                Label(g,value,new Rectangle(r.Right-190,r.Y+3,176,38),16,color,StringAlignment.Far);
                Rectangle track=new Rectangle(r.X+15,r.Bottom-21,r.Width-30,6);
                Fill(g,track,3,Line);
                if(total>0 && used>0)
                {
                    track.Width=(int)Math.Ceiling(track.Width*Math.Min(1,used/total));
                    Fill(g,track,3,color);
                }
            });
            y+=5;
        }
        // Keep the two traces and rate labels distinguishable even with a mint accent.
        static Color SecondRate { get { return Blue.ToArgb()==Mint.ToArgb()?Color.FromArgb(113,195,255):Blue; } }
        void Rates(string first,double a,string second,double b)
        {
            Block(78,(g,r,h)=>{
                for(int i=0;i<2;i++)
                {
                    var tile=new Rectangle(r.X+165*i,r.Y,159,r.Height);
                    Fill(g,tile,10,Card);
                    Label(g,i==0?first:second,new Rectangle(tile.X+14,r.Y+6,135,25),13,Sub);
                    Label(g,Reading.Speed(i==0?a:b),new Rectangle(tile.X+13,r.Y+29,138,38),
                        19,i==0?Mint:SecondRate);
                }
            });
            y+=6;
        }
        static string SizeText(double used,double total)
        {
            return Reading.N(used,"0.0")+" / "+Reading.N(total,"0.0"," GiB");
        }

        static Color TraceColor(Item metric)
        {
            if(metric==Item.Heat)return Gold;
            if(metric==Item.Vram || metric==Item.Ram)return Blue;
            if(metric==Item.Fan)return Color.FromArgb(198,175,255);
            return Mint;
        }
        static double ChartLimit(Item metric,double peak)
        {
            if(metric==Item.Heat)return Math.Max(100,Math.Ceiling(peak/20)*20);
            if(metric!=Item.Net && metric!=Item.Disk && metric!=Item.Fan)return 100;
            // Round up to a stable 1 / 2 / 5 scale shared by both directions.
            double top=Math.Max(1000,peak);
            double unit=Math.Pow(10,Math.Floor(Math.Log10(top)));
            return (top<=unit?1:top<=unit*2?2:top<=unit*5?5:10)*unit;
        }
        static string ChartValue(Item metric,double value)
        {
            if(metric==Item.Net || metric==Item.Disk)return Reading.Speed(value);
            if(metric==Item.Fan)return Reading.N(value,"0"," rpm");
            if(metric==Item.Heat)return Reading.N(value,"0.#"," °C");
            return Reading.N(value,"0.#","%");
        }
        static void DrawRun(Graphics g,Rectangle plot,List<PointF> run,Color color,bool end)
        {
            if(run.Count==0)return;
            var last=run[run.Count-1];
            if(run.Count>1)
            {
                var line=run.ToArray();
                using(var area=new GraphicsPath())
                using(var wash=new LinearGradientBrush(plot,Color.FromArgb(61,color),
                    Color.FromArgb(3,color),LinearGradientMode.Vertical))
                using(var pen=new Pen(color,1.8f){LineJoin=LineJoin.Round})
                {
                    area.AddLines(line);
                    area.AddLine(last.X,plot.Bottom,line[0].X,plot.Bottom);
                    area.CloseFigure();
                    g.FillPath(wash,area);
                    g.DrawLines(pen,line);
                }
            }
            if(end || run.Count==1)
            {
                float radius=end?2.8f:1.7f;
                if(end)using(var halo=new SolidBrush(Color.FromArgb(55,color)))
                    g.FillEllipse(halo,last.X-5,last.Y-5,10,10);
                using(var dot=new SolidBrush(color))
                    g.FillEllipse(dot,last.X-radius,last.Y-radius,radius*2,radius*2);
            }
            run.Clear();
        }
        static void Trace(Graphics g,Rectangle plot,List<PerformanceHistory.Point> points,
                          double limit,Color color,bool secondary)
        {
            var run=new List<PointF>(points.Count);
            double prior=0;
            foreach(var p in points)
            {
                double value=secondary?p.Second:p.First;
                if(double.IsNaN(value) || prior-p.Age>PerformanceHistory.Gap)
                    DrawRun(g,plot,run,color,false);
                if(double.IsNaN(value))continue;
                run.Add(new PointF(plot.Right-(float)(p.Age/PerformanceHistory.Window*plot.Width),
                    plot.Bottom-(float)(value/limit*plot.Height)));
                prior=p.Age;
            }
            DrawRun(g,plot,run,color,prior<=PerformanceHistory.Gap);
        }
        static void KeyDot(Graphics g,string text,int x,int y,Color color)
        {
            using(var dot=new SolidBrush(color))g.FillEllipse(dot,x,y-3.5f,7,7);
            Label(g,text,new Rectangle(x+11,y-12,104,24),12,Ink);
        }
        void HistoryChart(Item metric)
        {
            bool pair=metric==Item.Net || metric==Item.Disk;
            bool graphics=metric==Item.Gpu || metric==Item.Vram || metric==Item.Heat || metric==Item.Fan;
            if(graphics)
            {
                // Keep every GPU metric reachable even when its toolbar item is hidden.
                var items=new[]{Item.Gpu,Item.Vram,Item.Heat,Item.Fan};
                var names=new[]{"GPU load","VRAM","Temp","Fan"};
                for(int i=0;i<items.Length;i++)
                {
                    Item choice=items[i];
                    string text=names[i];
                    bool selected=choice==metric;
                    parts.Add(new Part { Rect=new Rectangle(16+i*82,y,78,30),
                        Click=point=>page=choice,
                        Draw=(g,r,hot)=>{
                            Fill(g,r,8,selected?Active:hot?Bright:Card);
                            Label(g,text,r,12.5f,selected?TraceColor(choice):Sub,StringAlignment.Center);
                        }});
                }
                y+=35;
            }
            Block(graphics?110:141,(g,r,hot)=>{
                Fill(g,r,10,Card);
                var data=Trends==null?new List<PerformanceHistory.Point>():Trends.Series(metric);
                Color color=TraceColor(metric);
                double peak=-1;
                foreach(var p in data)
                {
                    if(!double.IsNaN(p.First))peak=Math.Max(peak,p.First);
                    if(!double.IsNaN(p.Second))peak=Math.Max(peak,p.Second);
                }
                double limit=ChartLimit(metric,peak);
                if(pair)
                {
                    KeyDot(g,metric==Item.Net?"Download":"Read",r.Left+14,r.Top+19,Mint);
                    KeyDot(g,metric==Item.Net?"Upload":"Write",r.Left+126,r.Top+19,SecondRate);
                }
                else if(!graphics)
                {
                    KeyDot(g,metric==Item.Cpu?"CPU usage":"Memory use",r.Left+14,r.Top+19,color);
                    if(peak>=0)Label(g,"Peak  "+ChartValue(metric,peak),
                        new Rectangle(r.Right-152,r.Top+6,139,25),12,Sub,StringAlignment.Far);
                }
                var plot=Rectangle.FromLTRB(r.Left+15,r.Top+(graphics?14:42),r.Right-(pair?76:metric==Item.Fan?72:61),r.Bottom-28);
                using(var grid=new Pen(Color.FromArgb(145,Line),1))
                {
                    for(int i=0;i<5;i++)
                    {
                        float x=plot.Left+plot.Width*i/4f;
                        g.DrawLine(grid,x,plot.Top,x,plot.Bottom);
                    }
                    for(int i=0;i<3;i++)
                    {
                        int cy=plot.Top+(int)Math.Round(plot.Height*i/2f);
                        g.DrawLine(grid,plot.Left,cy,plot.Right,cy);
                        Label(g,ChartValue(metric,limit*(1-i/2d)),
                            new Rectangle(plot.Right+5,cy-10,r.Right-plot.Right-10,20),10.5f,Sub,StringAlignment.Far);
                    }
                }
                Label(g,"60s ago",new Rectangle(plot.Left-2,plot.Bottom+4,68,20),11,Sub);
                Label(g,"30s",new Rectangle(plot.Left+plot.Width/2-22,plot.Bottom+4,44,20),11,Sub,StringAlignment.Center);
                Label(g,"Now",new Rectangle(plot.Right-48,plot.Bottom+4,50,20),11,Sub,StringAlignment.Far);
                if(peak<0)
                {
                    Label(g,data.Count==0?"Collecting readings…":"No readings available",plot,12,Sub,StringAlignment.Center);
                    return;
                }
                Trace(g,plot,data,limit,color,false);
                if(pair)Trace(g,plot,data,limit,SecondRate,true);
            });
            y+=6;
        }

        void Statistics()
        {
            var d=current();
            HistoryChart(page);
            if(page!=Item.Net && page!=Item.Disk)
                Tile("Top apps","›",()=>{appSort=page==Item.Cpu?0:page==Item.Ram?1:2;Navigate(Item.TopApps);},
                    null,false,"\uE9D9");
            switch(page)
            {
                case Item.Net:
                    Header("Network activity","\uE839");
                    Rates("Download",d.Down,"Upload",d.Up);
                    Tile(network??"Reading connection…","",null,null,false,"\uE774");
                    External("Windows network settings","ms-settings:network-status");
                    return;
                case Item.Disk:
                    Header("Storage","\uEDA2");
                    Rates("Read",d.Read,"Write",d.Write);
                    Caption("Space used");
                    if(storage==null)Note("Reading drives…");
                    else foreach(var drive in storage)
                        Meter(drive.Item1,drive.Item2,drive.Item3,SizeText(drive.Item2/1073741824d,drive.Item3/1073741824d),Blue);
                    External("Windows storage settings","ms-settings:storagesense");
                    return;
                case Item.Cpu:
                    Header("Processor","\uE950");
                    Meter("CPU usage",d.Cpu,100,Reading.N(d.Cpu,"0.0","%"),Mint);
                    Tile(Host.CpuName,"",null,Environment.ProcessorCount+" logical processors");
                    Tile("Memory in use",SizeText(d.Ram,d.Total));
                    break;
                case Item.Ram:
                    Header("Memory","\uE950");
                    Meter("In use",d.Ram,d.Total,SizeText(d.Ram,d.Total),Blue);
                    Tile("Available",Reading.N(d.Total-d.Ram,"0.0"," GiB"));
                    Tile("Usage",Reading.N(d.Ram*100/d.Total,"0.0","%"));
                    break;
                default:
                    Header("Graphics","\uE7F4");
                    Caption(d.Adapter);
                    Meter("GPU usage",d.Gpu,100,Reading.N(d.Gpu,"0.0","%"),Mint);
                    Meter("Video memory",d.Vram,d.Capacity,SizeText(d.Vram,d.Capacity),Blue);
                    Tile("Temperature",Reading.N(d.Heat,"0.#"," °C"),null,null,page==Item.Heat);
                    Tile("Fan speed",Reading.N(d.Fan,"0"," RPM"),null,null,page==Item.Fan);
                    Tile("GPU clock",Reading.N(d.Clock,"0"," MHz"));
                    break;
            }
            External("Open Task Manager",Path.Combine(Environment.SystemDirectory,"Taskmgr.exe"));
        }

        TextBox search;
        List<Shortcut> apps;
        Shortcut firstResult;
        internal static List<Shortcut> Applications(bool startOnly=false)
        {
            var entries=new List<Shortcut>();
            var seen=new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
            var pending=new Queue<string>();
            foreach(var folder in new[]{Environment.SpecialFolder.Programs,Environment.SpecialFolder.CommonPrograms,
                Environment.SpecialFolder.DesktopDirectory,Environment.SpecialFolder.CommonDesktopDirectory})
            {
                if(startOnly && (folder==Environment.SpecialFolder.DesktopDirectory ||
                    folder==Environment.SpecialFolder.CommonDesktopDirectory))continue;
                string path=Environment.GetFolderPath(folder);
                if(!String.IsNullOrEmpty(path) && (!startOnly || (path.Length>2 && path[1]==':' &&
                    new DriveInfo(path.Substring(0,3)).DriveType==DriveType.Fixed))) pending.Enqueue(path);
            }
            while(pending.Count>0)
            {
                string dir=pending.Dequeue();
                try
                {
                    foreach(string p in Directory.EnumerateFiles(dir,"*.lnk"))
                        if(String.Equals(Path.GetExtension(p),".lnk",StringComparison.OrdinalIgnoreCase) && seen.Add(p))
                            entries.Add(new Shortcut(Path.GetFileNameWithoutExtension(p),p));
                    // Stay inside the Start menu. Do not follow links or recursively index user files.
                    if(dir==Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) ||
                        dir==Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory))continue;
                    foreach(string child in Directory.EnumerateDirectories(dir))
                        if((File.GetAttributes(child)&FileAttributes.ReparsePoint)==0)pending.Enqueue(child);
                }
                catch(IOException){}catch(UnauthorizedAccessException){}
            }
            return entries.OrderBy(s=>s.Label,StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        void Launch(Shortcut app)
        {
            if(app==null)return;
            try
            {
                string target=QuickLink.Normalize(app.Target);
                Close();using(System.Diagnostics.Process.Start(QuickLink.Launch(target))){}
            }catch(Exception){message="That shortcut is unavailable.";Build();}
        }
        void SearchApps()
        {
            if(search==null)
            {
                search=new TextBox {BorderStyle=BorderStyle.None,BackColor=Card,ForeColor=Ink,
                    Font=new Font("Segoe UI",15*scale,GraphicsUnit.Pixel),AccessibleName="Search apps and shortcuts",
                    Bounds=new Rectangle(Px(29),Px(63),Px(298),Px(24))};
                search.TextChanged+=delegate {message=null;offset=0;Build();};
                search.KeyDown+=(sender,e)=>{
                    if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;Launch(firstResult);}
                };
                Controls.Add(search);
            }
            string q=search.Text.Trim();
            var results=(apps==null?pins.AsEnumerable():pins.Concat(apps)).Where(s=>!s.IsTool)
                .GroupBy(s=>s.Target,StringComparer.OrdinalIgnoreCase).Select(group=>group.First());
            if(q.Length>0)results=results.Where(s=>s.Label.IndexOf(q,StringComparison.CurrentCultureIgnoreCase)>=0)
                .OrderByDescending(s=>s.Label.StartsWith(q,StringComparison.CurrentCultureIgnoreCase));
            var found=results.Take(100).ToList();
            firstResult=found.FirstOrDefault();
            Caption(q.Length==0?"Shortcuts and Start menu":"Results");
            if(found.Count==0)Note(apps==null?"Reading shortcuts…":"No matching shortcuts.");
            foreach(var app in found)
            {
                Tile(app.Label,"↗",()=>Launch(app),null,app==firstResult && q.Length>0,
                    pins.Contains(app)?"\uE718":"\uE71D");
                parts.Last().Hint=app.Target;
            }
            if(found.Count==100)Note("Type more to narrow down the results.");
            // Keep the search field in place when filtering near the bottom edge.
            y=Math.Max(y,580);
        }
    }
}
