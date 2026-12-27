using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;

namespace HardwareBar
{
    // Names come from Windows performance counters. No command lines,
    // document names, browser tabs or window titles are requested.
    internal sealed class AppLoad
    {
        public string Name;
        public double Cpu,Memory,Gpu;
        public int Count;
        internal readonly Dictionary<string,double> Engines=new Dictionary<string,double>();
        internal double Metric(int column){return column==1?Memory:column==2?Gpu:Cpu;}
        internal string Caption
        {
            get
            {
                switch(Name.ToLowerInvariant())
                {
                    case "chrome":return "Chrome";
                    case "msedge":return "Edge";
                    case "firefox":return "Firefox";
                    case "explorer":return "File Explorer";
                    case "dwm":return "Desktop Window Manager";
                    case "svchost":return "Service Host";
                    case "hardwarebar":case "luma":case "windual":case "windualcapture":return "Windual";
                    default:return Name.Length<1?"App":Char.ToUpperInvariant(Name[0])+Name.Substring(1);
                }
            }
        }
        internal string Value(int i)
        {
            double n=Metric(i);
            if(double.IsNaN(n))return "–";
            if(i==1)return n>=1073741824?(n/1073741824).ToString("0.0")+" GB":(n/1048576).ToString("0")+" MB";
            return n>0 && n<.05?"<0.1%":n.ToString("0.#")+"%";
        }
    }

    internal sealed class AppSampler
    {
        InstanceDataCollectionCollection previous;
        bool legacy;
        internal static string Group(string instance,int pid)
        {
            string suffix=":"+pid;
            if(instance.EndsWith(suffix,StringComparison.Ordinal))return instance.Substring(0,instance.Length-suffix.Length);
            int i=instance.LastIndexOf('#'),n;
            return i>0 && int.TryParse(instance.Substring(i+1),out n)?instance.Substring(0,i):instance;
        }
        internal static AppLoad Merge(Dictionary<string,AppLoad> groups,string name,double cpu,double bytes)
        {
            switch(name.ToLowerInvariant())
            {
                case "hardwarebar":case "luma":case "windual":case "windualcapture":name="Windual";break;
            }
            AppLoad value;
            if(!groups.TryGetValue(name,out value))groups[name]=value=new AppLoad{Name=name};
            value.Count++;
            value.Memory+=Math.Max(0,bytes);
            value.Cpu=Math.Min(100,value.Cpu+Math.Max(0,cpu));
            return value;
        }
        internal static void AddEngine(AppLoad usage,string engine,double share)
        {
            double before;
            usage.Engines.TryGetValue(engine,out before);
            usage.Engines[engine]=before+share;
            usage.Gpu=Math.Min(100,Math.Max(usage.Gpu,before+share));
        }
        internal List<AppLoad> Read(GpuShare[] engines)
        {
            InstanceDataCollectionCollection data=null;
            if(!legacy)
            {
                try{data=new PerformanceCounterCategory("Process V2").ReadCategory();}
                catch(InvalidOperationException){legacy=true;}
                if(data==null || data["Process ID"]==null)legacy=true;
            }
            if(legacy)data=new PerformanceCounterCategory("Process").ReadCategory();
            var ids=data[legacy?"ID Process":"Process ID"];
            var times=data["% Processor Time"];var memory=data["Working Set - Private"];
            var oldIds=previous==null?null:previous[legacy?"ID Process":"Process ID"];
            var oldTimes=previous==null?null:previous["% Processor Time"];
            var groups=new Dictionary<string,AppLoad>(StringComparer.OrdinalIgnoreCase);
            var byPid=new Dictionary<int,AppLoad>();
            if(ids==null || times==null || memory==null)throw new InvalidOperationException("Counters unavailable");
            foreach(InstanceData id in ids.Values)
            {
                string key=id.InstanceName;int pid=(int)id.RawValue;
                if(pid<=0 || key=="_Total" || byPid.ContainsKey(pid) || memory[key]==null)continue;
                string name=Group(key,pid);
                if(String.IsNullOrWhiteSpace(name))continue;
                double cpu=0;
                if(oldTimes!=null && oldIds!=null && oldIds[key]!=null && oldIds[key].RawValue==pid &&
                    oldTimes[key]!=null && times[key]!=null && times[key].RawValue>=oldTimes[key].RawValue)
                {
                    cpu=CounterSample.Calculate(oldTimes[key].Sample,times[key].Sample)/Math.Max(1,Environment.ProcessorCount);
                    if(!(cpu>=0) || double.IsInfinity(cpu))cpu=0;
                }
                byPid[pid]=Merge(groups,name,cpu,memory[key].RawValue);
            }
            if(engines!=null)
                foreach(var share in engines)
                {
                    AppLoad app;
                    if(byPid.TryGetValue(share.Process,out app))AddEngine(app,share.Engine,share.Percent);
                }
            foreach(var item in groups.Values)
            {
                if(previous==null)item.Cpu=double.NaN;
                if(engines==null)item.Gpu=double.NaN;
            }
            previous=data;
            return groups.Values.ToList();
        }
    }

    internal struct GpuShare
    {
        public readonly int Process;
        public readonly string Engine;
        public readonly double Percent;
        public GpuShare(int pid,string engine,double percent){Process=pid;Engine=engine;Percent=percent;}
    }

    internal sealed partial class Flyout
    {
        AppSampler appSampler;
        List<AppLoad> appUsage;
        int appSort;
        internal bool NeedsAppUsage {get{return page==Item.TopApps && Visible && !parked && !closed;}}
        void LoadApps()
        {
            if(refreshing || closed || parked || !Visible)return;
            var shared=features.SharedUsage==null?null:features.SharedUsage();
            if(shared!=null)
            {
                appSampler=null;appUsage=shared;message=null;Build();return;
            }
            if(appSampler==null)appSampler=new AppSampler();
            var reader=appSampler;var shares=current().AppGpu;
            Query(()=>reader.Read(shares),rows=>{appUsage=rows;message=null;});
        }
        void TopApps()
        {
            Header("Top apps","\uE9D9");
            var cfg=features.Config;
            Choices(new[]{"CPU","Memory","GPU"},appSort,i=>appSort=i,34);
            Choices(new[]{"Top 3","Top 5","Top 8"},cfg.AppRows,i=>{cfg.AppRows=i;cfg.Save();},31);
            int count=new[]{3,5,8}[cfg.AppRows];
            if(appUsage==null || appUsage.Count==0 || appUsage.All(a=>double.IsNaN(a.Metric(appSort))))
                Note(appUsage!=null && appSort==2?"Waiting for GPU engine readings…":"Measuring app usage…");
            else
            {
                var list=appUsage.Where(a=>!double.IsNaN(a.Metric(appSort))).OrderByDescending(a=>a.Metric(appSort)).ThenByDescending(a=>a.Memory)
                    .ThenBy(a=>a.Caption,StringComparer.Ordinal).Take(count).ToArray();
                var max=Math.Max(1,list[0].Metric(appSort));
                var tint=new[]{Mint,Blue,Gold}[appSort];
                Caption("By "+new[]{"CPU time","private memory","busiest GPU engine"}[appSort]+"   ·   Grouped by app");
                foreach(var item in list)
                {
                    var row=item;
                    int h=count==8?41:52;
                    Block(h,(g,r,hot)=>{
                        Fill(g,r,9,hot?Bright:Card);
                        var rect=new Rectangle(r.X+12,r.Y+2,r.Width-118,r.Height-11);
                        Label(g,row.Caption+(row.Count>1?"  ("+row.Count+")":""),rect,13,Ink);
                        Label(g,row.Value(appSort),new Rectangle(r.Right-106,rect.Y,94,rect.Height),14,tint,StringAlignment.Far);
                        var bar=new Rectangle(r.X+13,r.Bottom-9,r.Width-26,3);
                        Fill(g,bar,1,Line);bar.Width=(int)Math.Round(bar.Width*row.Metric(appSort)/max);
                        if(bar.Width>0)Fill(g,bar,1,tint);
                    });
                    parts.Last().Hint=row.Caption+"   ·   CPU "+row.Value(0)+"   ·   Memory "+row.Value(1)+"   ·   GPU "+row.Value(2);
                    y+=4;
                }
            }
            if(Windual.Available)Tile("Most used apps","›",Windual.OpenFrequent,null,false,"\uE823");
        }
    }
}
