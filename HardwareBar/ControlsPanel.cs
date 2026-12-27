using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace HardwareBar
{
    internal sealed partial class Flyout
    {
        List<AudioDevices.Device> outputs;
        List<AudioDevices.Channel> channels;
        List<Radios.Device> devices;
        List<Networks.Network> networks;
        List<Removable.Drive> drives;
        bool? wifi,bt;
        string network,networkStatus;
        int ticks,level=-1;
        bool muted,audioReady,refreshing;
        enum AudioView { Main, Outputs, Inputs, Mixer, Pair }
        AudioView audioView;
        Removable.Drive confirmDrive;

        // Dismissed panels and previous pages must never receive late results.
        async void Query<T>(Func<T> read,Action<T> show)
        {
            int request=generation;
            refreshing=true;
            try
            {
                T data=await Task.Run(read);
                if(!closed && generation==request)show(data);
            }
            catch(Exception)
            {
                if(!closed && generation==request)message="Couldn’t read this device. Try refreshing.";
            }
            finally
            {
                if(!closed && generation==request){refreshing=false;Build();}
            }
        }
        async void ChangeDevice(Func<bool> change,string failure,int wait=0)
        {
            if(busy || closed)return;
            int request=++generation;
            busy=true;message=null;
            try
            {
                bool ok=await Task.Run(change);
                if(closed || generation!=request)return;
                if(!ok)message=failure;
                else if(wait>0)
                {
                    message="Updating…";Build();
                    await Task.Delay(wait);
                    if(closed || generation!=request)return;
                    message=null;
                }
            }
            catch(Exception){if(!closed && generation==request)message=failure;}
            if(closed || generation!=request)return;
            busy=false;Fetch();
        }

        void Pulse()
        {
            if(busy || refreshing)return;
            ticks++;
            if(page==Item.Tools){Invalidate();return;}
            if(page==Item.Clips){ExpireClipConfirmation();if(features.Clips.Paused)Invalidate();return;}
            if(page==Item.TopApps){LoadApps();return;}
            if(page==Item.Music){ReadMusic();return;}
            if(page==Item.Display && gamePage){Build();return;}
            if(page==Item.Date || page<Item.Divider) Build();
            if(page==Item.Sound || (ticks%5==0 &&
                (page==Item.Bluetooth || page==Item.Wifi || page==Item.Net)))Fetch();
        }
        void Fetch()
        {
            if(closed || busy)return;
            refreshing=false;
            switch(page)
            {
                case Item.TopApps: LoadApps();break;
                case Item.Music: ReadMusic();break;
                case Item.Sound:
                    AudioView view=audioView;
                    Query(()=>{
                        int n;bool silent;
                        var list=view==AudioView.Main || view==AudioView.Outputs || view==AudioView.Pair?AudioDevices.Outputs():null;
                        var sessions=view==AudioView.Mixer?AudioDevices.Mixer():null;
                        var input=view==AudioView.Main || view==AudioView.Inputs?Microphone.Inspect():null;
                        if(!Volume.Read(out n,out silent))n=-1;
                        return new {list,sessions,n,silent,input};
                    },data=>{
                        if(data.list!=null)outputs=data.list;
                        channels=data.sessions;audioReady=true;
                        if(data.input!=null)UpdateInput(data.input);
                        level=data.n;muted=data.silent;current().Level=level;current().Muted=muted;
                    });
                    break;
                case Item.Wifi:
                    Query(()=>new {on=Radios.State(false),summary=Networks.Summary(),
                        names=Networks.List(),status=Networks.Status},data=>{
                        wifi=data.on;network=data.summary;networks=data.names;networkStatus=data.status;
                    });
                    break;
                case Item.Bluetooth:
                    Query(()=>new {on=Radios.State(true),paired=Radios.Devices()},
                        data=>{bt=data.on;devices=data.paired;});
                    break;
                case Item.Eject:
                    confirmDrive=null;
                    Query(Removable.List,list=>drives=list);break;
                case Item.Display: ReadDisplays();break;
                case Item.Net: Query(Networks.Summary,s=>network=s);break;
                case Item.Disk: Query(FreeSpace,list=>storage=list);break;
                case Item.Search: Query(()=>Applications(),list=>apps=list);break;
            }
        }
        void Master()
        {
            int n=audioReady?level:current().Level;
            bool silent=audioReady?muted:current().Muted;
            if(n<0){Slider("Volume",-1,null,status:audioReady?"No output":"Reading…");return;}
            Slider("Volume",n,value=>{
                if(busy)return;
                level=value;
                ChangeDevice(()=>Volume.Set(value),"Couldn’t change volume.");
            },()=>{
                if(busy)return;
                muted=!silent;
                ChangeDevice(Volume.ToggleMute,"Couldn’t change mute.");
            },silent);
        }
        void AudioDetails(AudioView view)
        {
            if(busy)return;
            audioView=view;
            Navigate(Item.Sound);
        }
        void Sound()
        {
            switch(audioView)
            {
                case AudioView.Pair: SwitchPair();return;
                case AudioView.Outputs:
                    Header("Output device","\uE767");
                    if(outputs==null)Note("Finding audio outputs…");
                    else if(outputs.Count==0)Note("No audio outputs available.");
                    else foreach(var output in outputs)
                    {
                        Action select=()=>ChangeDevice(()=>AudioDevices.Select(output.Id),"Windows couldn’t switch outputs.");
                        Tile(output.Name,output.Current?"Active":"",output.Current?null:select,null,output.Current,
                            output.Current?"\uE73E":"\uE7F5");
                    }
                    return;
                case AudioView.Inputs:
                    Header("Input device","\uE720");
                    InputDevices();
                    return;
                case AudioView.Mixer:
                    Header("App mixer","\uE9E9");
                    Caption("Volume by app");
                    if(channels==null)Note("Reading audio sessions…");
                    else if(channels.Count==0)Note("Play audio in an app to see its volume here.");
                    else foreach(var channel in channels)
                    {
                        Slider(channel.Name,channel.Level,value=>{
                            if(busy)return;
                            channel.Level=value;
                            ChangeDevice(()=>AudioDevices.SetLevel(channel.Id,value),"Couldn’t change app volume.");
                        },()=>{
                            if(busy)return;
                            channel.Muted=!channel.Muted;
                            ChangeDevice(()=>AudioDevices.ToggleMute(channel.Id),"Couldn’t change app mute.");
                        },channel.Muted);
                    }
                    return;
            }
            Header("Sound","\uE767");
            var outputDevice=outputs==null?null:outputs.FirstOrDefault(d=>d.Current);
            var inputDevice=micState==null?null:micState.Inputs.FirstOrDefault(d=>d.Id==micState.Id);
            Tile("Output device","›",()=>AudioDetails(AudioView.Outputs),outputDevice==null?
                (outputs==null?"Finding speakers…":"Select an output"):outputDevice.Name,false,"\uE7F5");
            Master();
            var cfg=features.Config;
            bool paired=OutputSwitch.Enabled(cfg);
            Tile("Quick switch","›",EditOutputs,paired?"Right-click the speaker to switch":
                "Choose two favorite outputs",false,"\uE8AB");
            if(paired)parts.Last().Hint="Quick switch\n"+OutputLabel(outputs,cfg.OutputA)+"\n"+OutputLabel(outputs,cfg.OutputB);
            Tile("App mixer","›",()=>AudioDetails(AudioView.Mixer),null,false,"\uE9E9");
            y+=10;
            Tile("Microphone","›",()=>AudioDetails(AudioView.Inputs),inputDevice==null?
                (micState==null?"Finding microphones…":"Select an input"):inputDevice.Name,false,"\uE720");
            MicrophoneLevels();
            External("Windows sound settings","ms-settings:sound");
        }
        static string StateText(bool? on){return on.HasValue?(on.Value?"On":"Off"):"";}
        void Radio(bool bluetooth,bool? state,bool loaded)
        {
            string name=bluetooth?"Bluetooth":"Wi-Fi";
            string value=state.HasValue?StateText(state):(loaded?"Unavailable":"Checking…");
            Block(53,(g,r,hot)=>{
                Fill(g,r,10,hot && state.HasValue?Bright:Card);
                Label(g,name,new Rectangle(r.X+14,r.Y,132,r.Height),14,Ink);
                Label(g,busy?"Updating…":value,new Rectangle(r.X+141,r.Y,106,r.Height),
                    13,state==true?Mint:Sub,StringAlignment.Far);
                var track=new Rectangle(r.Right-58,r.Y+15,44,23);
                Fill(g,track,12,state==true?Mint:Line);
                Fill(g,new Rectangle(track.X+(state==true?24:3),track.Y+3,17,17),9,state==true?Strip.Base:Ink);
            },state.HasValue?(Action<Point>)(p=>ChangeDevice(()=>Radios.Set(bluetooth,!state.Value),
                "Windows couldn’t switch "+name+".",bluetooth?600:1500)):null);
            y+=6;
        }
        void Bluetooth()
        {
            Header("Bluetooth","\uE702");
            Radio(true,bt,devices!=null);
            Caption("Paired devices");
            if(devices==null)Note("Reading devices…");
            else if(devices.Count==0)Note("No paired devices reported.");
            else foreach(var device in devices.OrderByDescending(d=>d.Connected))
                Tile(device.Name,device.Connected?"Connected":"Paired",null,null,device.Connected,"\uE702");
            External("Pair or manage in Windows","ms-settings:bluetooth");
        }
        void Wireless()
        {
            Header("Wi-Fi","\uE701");
            Radio(false,wifi,networks!=null);
            if(network!=null)Tile(network,"",null,null,false,"\uE839");
            if(networks==null)Note("Reading networks…");
            else if(wifi!=false)
            {
                if(!String.IsNullOrEmpty(networkStatus))Note(networkStatus);
                if(networks.Count>0)Caption("Wi-Fi networks");
                foreach(var n in networks)
                {
                    bool canJoin=n.Saved && n.Detail!="Unavailable";
                    string value=n.Connected?"Disconnect":canJoin?"Connect":"";
                    string detail=n.Detail+(n.Signal>0?"   ·   "+n.Signal+"%":"");
                    Action click=()=>ChangeDevice(()=>n.Connected?Networks.Disconnect(n.Id):Networks.Connect(n.Id),
                        "Couldn’t change the Wi-Fi connection.",2400);
                    Tile(n.Name,value,canJoin || n.Connected?click:null,detail,n.Connected,"\uE701");
                }
            }
            External("Manage Wi-Fi in Windows","ms-settings:network-wifi");
        }
        void Drives()
        {
            Header("Remove hardware","\uE88E");
            if(confirmDrive!=null)
            {
                var drive=confirmDrive;
                Caption("Eject this drive?");
                Tile(drive.Name,"",null,drive.Detail);
                Note("Save your work and close files on this drive first.");
                Tile("Eject drive","Eject",()=>{
                    confirmDrive=null;message="Requesting safe removal…";
                    drives=null;
                    Query(()=>Removable.Eject(drive.Id),status=>{message=status;Fetch();});
                },null,true);
                Tile("Cancel","",()=>confirmDrive=null);
                return;
            }
            if(drives==null)Note("Checking USB storage…");
            else if(drives.Count==0)Note("No single-volume USB drive available.");
            else foreach(var drive in drives)
                Tile(drive.Name,"Eject…",()=>{confirmDrive=drive;offset=0;},drive.Detail);
            External("Other devices in Windows","eject");
        }
    }
}
