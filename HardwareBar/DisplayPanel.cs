using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace HardwareBar
{
    internal sealed partial class Flyout
    {
        sealed class MonitorRow
        {
            public Brightness.Channel Channel;
            public string Name,Status="Reading…",ContrastStatus="Reading…";
            public int Value=-1,Contrast=-1;
            public bool Saving;
        }
        readonly List<MonitorRow> displays=new List<MonitorRow>();
        bool project,readingInputs;
        int mode,displayFetch=-1;
        MonitorRow sourceRow;
        Brightness.Inputs inputs;
        byte pendingInput;
        static readonly string[] Modes={"PC screen only","Duplicate","Extend","Second screen only"};
        [DllImport("user32.dll")]
        static extern int SetDisplayConfig(uint count,IntPtr paths,uint length,IntPtr data,uint flags);

        // A pinned panel may outlive a page or move to another screen during DDC calls.
        bool DisplayActive(int request)
        {
            return !Volatile.Read(ref closed) && Volatile.Read(ref generation)==request && page==Item.Display;
        }
        void ReadDisplays()
        {
            if(displayFetch==generation)return;
            displayFetch=generation;
            pendingInput=0;
            if(gamePage){ReadGameScreens();Build();return;}
            if(project)
            {
                if(sourceRow!=null)ReadInputs(sourceRow);
                return;
            }
            sourceRow=null;
            displays.Clear();
            foreach(var screen in Screen.AllScreens)
                displays.Add(new MonitorRow {Name=Host.DisplayName(screen),
                    Channel=new Brightness.Channel(Host.Monitor(screen))});
            foreach(var row in displays) ReadLevels(row);
            Build();
        }
        async void ReadLevels(MonitorRow row)
        {
            int value=-1,contrast=-1,request=generation;
            try {await Task.Run(()=>row.Channel.ReadLevels(out value,out contrast,()=>DisplayActive(request)));}
            catch(Exception){}
            if(!DisplayActive(request))return;
            row.Value=value;row.Contrast=contrast;
            row.Status=value>=0?null:"Unavailable";
            row.ContrastStatus=contrast>=0?null:"Unavailable";
            Build();
        }
        async void AdjustLevel(MonitorRow row,bool contrast,int target)
        {
            if(row.Saving || row.Channel==null || closed)return;
            int previous=contrast?row.Contrast:row.Value,request=generation;
            row.Saving=true;
            if(contrast){row.Contrast=target;row.ContrastStatus="Saving…";}
            else {row.Value=target;row.Status="Saving…";}
            bool ok=false;
            try {ok=await Task.Run(()=>row.Channel.SetLevel(contrast,target,()=>DisplayActive(request)));}
            catch(Exception){}
            if(!DisplayActive(request))return;
            row.Saving=false;
            if(contrast){if(!ok)row.Contrast=previous;row.ContrastStatus=ok?null:"Try again";}
            else {if(!ok)row.Value=previous;row.Status=ok?null:"Try again";}
            Build();
        }
        void Displays()
        {
            if(gamePage){GamePage();return;}
            if(project)
            {
                if(sourceRow!=null)InputSources();
                else Projection();
                return;
            }
            Header("Display","\uE7F4");
            Tile("Game + video",(features.Game.Testing?"Testing":features.Config.Gaming.ToString())+"   ›",()=>{
                gamePage=true;Navigate(Item.Display);
            },null,false,"\uE7FC");
            foreach(var row in displays)
            {
                Block(22,(g,r,h)=>Label(g,row.Name,r,13,Sub));
                Action<int> light=v=>AdjustLevel(row,false,v), contrast=v=>AdjustLevel(row,true,v);
                Slider("Brightness",row.Value,row.Value<0 || row.Saving?null:light,null,false,row.Status);
                Slider("Contrast",row.Contrast,row.Contrast<0 || row.Saving?null:contrast,null,false,row.ContrastStatus);
                Tile("Monitor input","›",()=>{
                    project=true;sourceRow=row;inputs=null;pendingInput=0;readingInputs=true;
                    Navigate(Item.Display);
                },null,false,"\uE7F4");
            }
            DisplayLink(16,"Projection mode","\uEBC6",()=>{project=true;sourceRow=null;mode=0;Navigate(Item.Display);});
            DisplayLink(182,"Windows settings","\uE8A7",()=>{Close();Host.Run("ms-settings:display");});
            y+=44;
        }
        void DisplayLink(int left,string label,string icon,Action action)
        {
            parts.Add(new Part{Rect=new System.Drawing.Rectangle(left,y,158,40),Hint=label,Click=p=>action(),Draw=(g,r,h)=>{
                Fill(g,r,10,h?Bright:Card);
                Symbol(g,icon,new System.Drawing.Rectangle(r.X+7,r.Y,25,r.Height),14,Blue);
                Label(g,label,new System.Drawing.Rectangle(r.X+34,r.Y,121,r.Height),12.5f,Ink);
            }});
        }

        // Reading the DDC capabilities string takes several seconds on some
        // displays, so only request it when opening this monitor's input page.
        async void ReadInputs(MonitorRow row)
        {
            int request=generation;
            inputs=null;readingInputs=true;
            Brightness.Inputs found=null;
            try {found=await Task.Run(()=>row.Channel.ReadInputs(()=>DisplayActive(request)));}
            catch(Exception){}
            if(!DisplayActive(request))return;
            inputs=found;readingInputs=false;
            Build();
        }
        void InputSources()
        {
            Header("Monitor input","\uE7F4");
            Caption(sourceRow.Name);
            if(readingInputs){Note("Reading available inputs from the monitor…");return;}
            if(inputs==null)
            {
                Note("Input switching is unavailable. Check DDC/CI in the monitor menu.");
                Tile("Try again","",Reload);
                return;
            }
            if(pendingInput!=0)
            {
                Tile(inputs.Name(inputs.Current)+"   →   "+inputs.Name(pendingInput),"",null,
                    "Input code 0x"+pendingInput.ToString("X2"));
                Note("This screen may go blank. Use the monitor’s physical controls to switch back.");
                if(busy){Note("Switching input…");return;}
                Tile("Switch input","Confirm",ApplyInput,null,true);
                Tile("Cancel","",()=>{pendingInput=0;message=null;});
                return;
            }
            foreach(byte code in inputs.Codes)
            {
                bool selected=code==inputs.Current;
                Action choose=()=>{pendingInput=code;offset=0;message=null;};
                Tile(inputs.Name(code),selected?"Current":"›",selected?null:choose,
                    "Input code 0x"+code.ToString("X2"),selected);
            }
        }
        async void ApplyInput()
        {
            if(busy || inputs==null || pendingInput==0)return;
            int request=generation;
            byte code=pendingInput;
            var approved=inputs;
            var target=sourceRow.Channel;
            busy=true;message=null;
            bool ok=false;
            try {ok=await Task.Run(()=>target.SwitchInput(approved,code,()=>DisplayActive(request)));}
            catch(Exception){}
            if(!DisplayActive(request))return;
            busy=false;pendingInput=0;
            if(ok){if(Pinned)Back();else Close();return;}
            inputs=null;message="The monitor did not confirm the input change.";
            Build();
        }
        void Projection()
        {
            Header("Project","\uE7F4");
            if(mode==0)
            {
                Caption("Choose a display mode");
                for(int i=0;i<Modes.Length;i++)
                {
                    int index=i;
                    Tile(Modes[i],"›",()=>mode=index+1);
                }
                return;
            }
            Caption("Change display mode?");
            Tile(Modes[mode-1],"",null,"This may turn off one of your screens.");
            if(busy){Note("Applying display mode…");return;}
            Tile("Apply display mode","Apply",ApplyProjection,null,true);
            Tile("Cancel","",()=>{mode=0;message=null;});
        }
        async void ApplyProjection()
        {
            if(busy || mode<1 || mode>Modes.Length)return;
            const uint SDC_APPLY=0x80;
            uint flags=SDC_APPLY | (1u<<(mode-1));
            int request=generation;
            busy=true;message=null;
            bool ok=false;
            try {ok=await Task.Run(()=>DisplayActive(request) &&
                SetDisplayConfig(0,IntPtr.Zero,0,IntPtr.Zero,flags)==0);}
            catch(Exception){}
            if(!DisplayActive(request))return;
            busy=false;
            if(ok){if(Pinned)Back();else Close();return;}
            message="Windows couldn’t use this display mode.";Build();
        }
    }
}
