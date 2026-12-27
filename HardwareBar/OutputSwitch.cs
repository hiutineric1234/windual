using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace HardwareBar
{
    internal static class OutputSwitch
    {
        public static bool Enabled(Settings cfg)
        {
            return !String.IsNullOrEmpty(cfg.OutputA) && !String.IsNullOrEmpty(cfg.OutputB) && cfg.OutputA!=cfg.OutputB;
        }
        internal static AudioDevices.Device Next(string first,string second,List<AudioDevices.Device> devices)
        {
            if(String.IsNullOrEmpty(first) || String.IsNullOrEmpty(second) || first==second)return null;
            var a=devices.FirstOrDefault(d=>d.Id==first);
            var b=devices.FirstOrDefault(d=>d.Id==second);
            if(a==null || b==null)return null;
            return a.Current?b:a;
        }
        internal static string Toggle(string first,string second,Func<List<AudioDevices.Device>> read,Func<string,bool> select)
        {
            var target=Next(first,second,read());
            if(target==null)return "Output unavailable. Check Sound → Quick switch.";
            if(!select(target.Id))return "Windows couldn’t switch the output.";
            var current=read().FirstOrDefault(d=>d.Current);
            if(current==null || current.Id!=target.Id)return "The selected output is unavailable.";
            return "Playing through  ·  "+current.Name;
        }
    }

    internal sealed partial class Controller
    {
        bool switching;
        internal async void SwitchOutput(Toolbar bar)
        {
            if(switching || disposed || !OutputSwitch.Enabled(Config))return;
            switching=true;
            string first=Config.OutputA,second=Config.OutputB;
            string result;
            try {result=await Task.Run(()=>OutputSwitch.Toggle(first,second,AudioDevices.Outputs,AudioDevices.Select));}
            catch(Exception){result="Windows couldn’t switch the output.";}
            finally {switching=false;}
            if(disposed || bar.IsDisposed)return;
            foreach(var window in panels.ToArray())window.RefreshSoundDevices();
            bar.OutputResult(result);
        }
    }

    internal sealed partial class Toolbar
    {
        internal void OutputResult(string result)
        {
            if(!Visible || IsDisposed)return;
            int n;bool mute;
            if(Volume.Read(out n,out mute)){app.Current.Level=n;app.Current.Muted=mute;}
            var c=layout.Cells.Find(c1=>c1.Kind==Item.Sound);
            int x=(int)((c.X+c.W/2)*Factor),y=(int)((c.Y+c.H/2)*Factor);
            tip.Hide(this);
            if(layout.Vertical)x=app.Config.Edge==BarEdge.Right?-Math.Min(450,TextRenderer.MeasureText(result,Font).Width+30):Width+6;
            else y=Height+4;
            tip.Show(result,this,x,y,2300);
            Invalidate();
        }
    }

    internal sealed partial class Flyout
    {
        string outputA,outputB;
        int editOutput;
        internal void RefreshSoundDevices(){if(page==Item.Sound && !busy && !closed)Reload();}
        static string OutputLabel(List<AudioDevices.Device> list,string id)
        {
            if(String.IsNullOrEmpty(id))return "Choose a device";
            var item=list==null?null:list.FirstOrDefault(d=>d.Id==id);
            return item!=null?item.Name:list==null?"Reading devices…":"Disconnected";
        }
        void EditOutputs()
        {
            outputA=features.Config.OutputA;outputB=features.Config.OutputB;
            editOutput=String.IsNullOrEmpty(outputA)?0:1;
            AudioDetails(AudioView.Pair);
        }
        void SwitchPair()
        {
            Header("Quick switch","\uE8AB");
            Note("Right-click the speaker on the bar to switch between these two outputs.");
            for(int i=0;i<2;i++)
            {
                int slot=i;
                Tile("Output "+(i+1),slot==editOutput?"Editing":"Edit",()=>editOutput=slot,
                    OutputLabel(outputs,slot==0?outputA:outputB),slot==editOutput,slot==0?"\uE7F5":"\uE7F6");
            }
            Caption("Choose output "+(editOutput+1));
            if(outputs==null)Note("Finding devices…");
            else if(outputs.Count==0)Note("No connected devices.");
            else foreach(var item in outputs)
            {
                bool chosen=item.Id==(editOutput==0?outputA:outputB);
                bool used=item.Id==(editOutput==0?outputB:outputA);
                Tile(item.Name,chosen?"Selected":used?"Swap":"",()=>{
                    if(editOutput==0){if(used)outputB=outputA;outputA=item.Id;}
                    else {if(used)outputA=outputB;outputB=item.Id;}
                    if(String.IsNullOrEmpty(outputA))editOutput=0;
                    else if(String.IsNullOrEmpty(outputB))editOutput=1;
                    message=null;
                },null,chosen,chosen?"\uE73E":"\uE767");
            }
            y+=6;
            Choices(new[]{"Turn off","Save pair"},1,i=>{
                if(i==1 && (outputs==null || OutputSwitch.Next(outputA,outputB,outputs)==null))
                {message="Choose two different connected outputs.";return;}
                var cfg=features.Config;
                cfg.OutputA=i==0?"":outputA;cfg.OutputB=i==0?"":outputB;cfg.Save();
                Back();
            },41);
        }
    }
}
