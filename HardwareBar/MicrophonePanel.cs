using System;
using System.Drawing;
using System.Threading.Tasks;

namespace HardwareBar
{
    internal sealed partial class Flyout
    {
        Microphone.Snapshot micState;
        bool meterPending;
        float micPeak = float.NaN;
        Rectangle meterBounds;

        bool ShowsMicMeter {get{return page==Item.Sound && audioView==AudioView.Main;}}

        void UpdateInput(Microphone.Snapshot state)
        {
            if (micState == null || state.Id != micState.Id || state.Muted != micState.Muted)
                micPeak = float.NaN;
            micState = state;
        }

        // One in-flight query at most. A meter refresh paints just its rectangle
        // and never rebuilds the layout or interrupts a volume drag.
        async void MeterTick()
        {
            if (closed || !Visible || !ShowsMicMeter || meterPending || busy ||
                refreshing || micState == null || micState.Muted || micState.Level < 0 ||
                String.IsNullOrEmpty(micState.Id)) return;
            string id = micState.Id;
            int request = generation;
            meterPending = true;
            float sample = -1;
            try { sample = await Task.Run(() => Microphone.Peak(id)); }
            catch (Exception) { }
            finally { meterPending = false; }
            if (closed || !Visible || !ShowsMicMeter || request != generation ||
                micState == null || id != micState.Id || micState.Muted || micPeak == sample) return;
            micPeak = sample;
            Invalidate(new Rectangle(Px(meterBounds.X)-1, Px(meterBounds.Y-offset)-1,
                                     Px(meterBounds.Width)+2, Px(meterBounds.Height)+2));
        }

        void InputMeter(bool silent)
        {
            meterBounds = new Rectangle(16, y, Body, 60);
            Block(60, (g,r,hot) => {
                Fill(g, r, 10, Card);
                Label(g, "Input peak", new Rectangle(r.X+13, r.Y+4, 150, 26), 13, Ink);
                double db = micPeak > 0 ? 20 * Math.Log10(micPeak) : -60;
                string value = silent ? "Muted" : float.IsNaN(micPeak) ? "Checking…" :
                    micPeak < 0 ? "Unavailable" : micPeak == 0 ? "No signal" :
                    db < -60 ? "< −60 dBFS" : db.ToString("0") + " dBFS";
                Label(g, value, new Rectangle(r.X+163, r.Y+4, r.Width-176, 26),
                      13, silent ? Gold : micPeak > 0 ? Mint : Sub, StringAlignment.Far);
                int count = silent ? 0 : Math.Max(0, Math.Min(30, (int)Math.Ceiling((60+db)/2)));
                for (int i=0; i<30; i++)
                {
                    Color color = i >= count ? Line : i >= 28 ? Color.FromArgb(255,137,126) :
                                  i >= 24 ? Gold : Mint;
                    Fill(g, new Rectangle(r.X+13+i*10, r.Y+35, 8, 12), 3, color);
                }
            });
            y += 5;
        }

        void MicrophoneLevels()
        {
            var state=micState;
            if(state==null || state.Level<0 || String.IsNullOrEmpty(state.Id))
            {
                Slider("Input volume",-1,null,status:state==null?"Reading…":"Unavailable");
                return;
            }
            string id=state.Id;
            Slider("Input volume",state.Level,value=>{
                if(busy)return;
                state.Level=value;
                ChangeDevice(()=>Microphone.Set(id,value),"Couldn’t change microphone volume.");
            },()=>ChangeDevice(()=>Microphone.ToggleMute(id),"Couldn’t change microphone mute."),state.Muted,mic:true);
            InputMeter(state.Muted);
        }
        void InputDevices()
        {
            var state=micState;
            if(state==null){Note("Finding microphones…");return;}
            if(state.Inputs.Count==0){Note("No audio inputs available.");return;}
            foreach(var input in state.Inputs)
            {
                bool selected=input.Id==state.Id;
                Action select=()=>ChangeDevice(()=>Microphone.Select(input.Id),
                    "Windows couldn’t switch inputs. Check Sound settings.",250);
                Tile(input.Name,selected?"Active":"",selected?null:select,
                    null,selected,selected?"\uE73E":"\uE720");
            }
        }
    }
}
