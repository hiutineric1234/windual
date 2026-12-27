using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace HardwareBar
{
    internal sealed class FrameSample
    {
        public double Median,P99;
        public int Count;
        public bool Displayed;
        public string Error;
        internal static FrameSample Failed(string reason){return new FrameSample{Error=reason};}
    }

    // PresentMon reports separate swap chains. Mixing the HUD or loading
    // animation with the main chain would create fictitious frame intervals.
    internal sealed class FrameReader
    {
        sealed class Chain
        {
            internal readonly List<double> Display=new List<double>(),Submit=new List<double>();
        }
        readonly Dictionary<string,Chain> chains=new Dictionary<string,Chain>();
        readonly int pid;
        int chainIndex,idIndex,displayIndex,submitIndex,droppedIndex;
        bool header;
        public FrameReader(int game){pid=game;}
        static void Add(List<double> values,string[] fields,int index)
        {
            double interval;
            if(index>=0 && index<fields.Length && values.Count<60000 &&
                double.TryParse(fields[index],NumberStyles.Float,CultureInfo.InvariantCulture,out interval) &&
                interval>0 && interval<12000)values.Add(interval);
        }
        public void Line(string line)
        {
            if(string.IsNullOrWhiteSpace(line) || line.Length>4096)return;
            var fields=line.Split(',');
            if(!header)
            {
                var names=fields.Select(x=>x.Trim().ToLowerInvariant()).ToList();
                chainIndex=names.IndexOf("swapchainaddress");idIndex=names.IndexOf("processid");
                displayIndex=names.IndexOf("msbetweendisplaychange");submitIndex=names.IndexOf("msbetweenpresents");
                droppedIndex=names.IndexOf("dropped");
                header=chainIndex>=0 && idIndex>=0 && submitIndex>=0;
                return;
            }
            int found;
            if(fields.Length<=Math.Max(chainIndex,idIndex) || !int.TryParse(fields[idIndex],out found) || found!=pid)return;
            string key=fields[chainIndex];
            Chain c;
            if(!chains.TryGetValue(key,out c))
            {
                if(chains.Count>=24)return;
                chains[key]=c=new Chain();
                return; // The previous frame may predate this capture.
            }
            Add(c.Submit,fields,submitIndex);
            if(droppedIndex<0 || (droppedIndex<fields.Length && fields[droppedIndex]=="0"))
                Add(c.Display,fields,displayIndex);
        }
        public FrameSample Finish(double minimumMs)
        {
            var main=chains.Values.OrderByDescending(c=>c.Submit.Count).FirstOrDefault();
            if(main==null)return FrameSample.Failed("No game frames were available.");
            bool display=main.Display.Count>=100 && main.Display.Sum()>=minimumMs;
            var values=display?main.Display:main.Submit;
            if(values.Count<100 || values.Sum()<minimumMs)
                return FrameSample.Failed("Too few frames. Try again during play.");
            values.Sort();
            return new FrameSample{Median=values[(values.Count-1)/2],
                P99=values[(int)Math.Ceiling(values.Count*.99)-1],Count=values.Count,Displayed=display};
        }
    }

    internal interface IFrameRun
    {
        Task<FrameSample> Result {get;}
        void Cancel();
    }

    // A short, user-requested capture uses the driver's own console utility.
    // Read only the selected PID, in memory, without input tracking or an overlay.
    internal sealed class FrameRun : IFrameRun
    {
        internal static readonly string Tool=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            @"AMD\CNext\CNext\PresentMon-x64.exe");
        public static bool Available {get{return File.Exists(Tool);}}
        readonly string session="HardwareBar_"+Guid.NewGuid().ToString("N");
        volatile bool cancelled;
        public Task<FrameSample> Result {get;private set;}
        internal FrameRun(int pid,int seconds=12)
        {
            Result=Task.Run(()=>Capture(pid,seconds));
        }
        ProcessStartInfo Command(string arguments)
        {
            return new ProcessStartInfo(Tool,"--session_name "+session+" "+arguments) {
                UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,
                WorkingDirectory=Path.GetDirectoryName(Tool),RedirectStandardOutput=true,RedirectStandardError=true
            };
        }
        public void Cancel(){cancelled=true;}
        void StopSession()
        {
            // Never stop the default session or a capture started by another app.
            try
            {
                using(var end=Process.Start(Command("--terminate_existing_session --no_console_stats --no_csv")))
                    if(end!=null)end.WaitForExit(1400);
            }catch(Exception){}
        }
        FrameSample Capture(int pid,int seconds)
        {
            try
            {
                if(!Available || pid<=0 || cancelled)return FrameSample.Failed("Frame capture unavailable.");
                var reader=new FrameReader(pid);
                string arguments="--process_id "+pid+" --output_stdout --no_console_stats --no_track_input "+
                    "--no_track_gpu --v1_metrics --terminate_after_timed --timed "+seconds;
                using(var process=new Process{StartInfo=Command(arguments)})
                {
                    process.OutputDataReceived+=(s,e)=>{if(!cancelled && e.Data!=null)reader.Line(e.Data);};
                    process.ErrorDataReceived+=(s,e)=>{}; // Drain console warnings without retaining paths or names.
                    if(!process.Start())return FrameSample.Failed("Could not start PresentMon.");
                    process.BeginOutputReadLine();process.BeginErrorReadLine();
                    var timer=Stopwatch.StartNew();
                    while(!process.WaitForExit(250))
                    {
                        if(cancelled || timer.Elapsed.TotalSeconds>seconds+6)
                        {
                            if(timer.ElapsedMilliseconds<500)Thread.Sleep(300);
                            StopSession();
                            process.WaitForExit(2100);
                            return FrameSample.Failed(cancelled?"Test cancelled.":"Frame capture timed out.");
                        }
                    }
                    process.WaitForExit(); // Finish asynchronous stdout delivery.
                    if(process.ExitCode!=0)return FrameSample.Failed("PresentMon could not read game frames.");
                    return reader.Finish(seconds*750d);
                }
            }
            catch(Exception){return FrameSample.Failed("Frame capture unavailable. Quiet mode still works.");}
        }
    }
}
