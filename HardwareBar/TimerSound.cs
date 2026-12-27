using System;
using System.IO;
using System.Media;
using System.Reflection;

namespace HardwareBar
{
    // Levels are applied to a private PCM copy, never to Windows or another app.
    internal sealed class TimerSound : IDisposable
    {
        SoundPlayer voice;
        readonly System.Diagnostics.Stopwatch elapsed=new System.Diagnostics.Stopwatch();
        internal bool IsPlaying {get{return voice!=null && elapsed.Elapsed.TotalSeconds<PlaybackSeconds+.2;}}
        MemoryStream stream;
        internal double PlaybackSeconds {get;private set;}
        internal static byte[] Cue(int tone,int level,int plays=1)
        {
            string resource=tone==1?"HardwareBar.Wood.wav":"HardwareBar.Glass.wav";
            byte[] data;
            using(var wav=Assembly.GetExecutingAssembly().GetManifestResourceStream(resource))
            {
                if(wav==null)throw new InvalidDataException("Timer sound not installed.");
                using(var reader=new BinaryReader(wav))data=reader.ReadBytes(checked((int)wav.Length));
            }
            // Our two bundled samples are canonical stereo WAVE with signed PCM16 data.
            if(data.Length<44 || BitConverter.ToInt32(data,36)!=0x61746164 ||
               BitConverter.ToInt32(data,40)!=data.Length-44 || BitConverter.ToInt16(data,34)!=16)
                throw new InvalidDataException("Invalid timer sound.");
            int gain=Math.Max(0,Math.Min(100,level));
            if(gain<100)for(int i=44;i+1<data.Length;i+=2)
            {
                int v=BitConverter.ToInt16(data,i)*gain/100;
                data[i]=unchecked((byte)v);
                data[i+1]=unchecked((byte)(v>>8));
            }
            // Build one finite WAVE so Dismiss cancels every remaining play at once.
            plays=Math.Max(1,Math.Min(3,plays));
            if(plays==1)return data;
            int audio=data.Length-44;
            int gap=BitConverter.ToInt32(data,28)*160/1000; // 160 ms after the natural decay
            var sequence=new byte[44+audio*plays+gap*(plays-1)];
            Buffer.BlockCopy(data,0,sequence,0,44);
            Buffer.BlockCopy(BitConverter.GetBytes(sequence.Length-8),0,sequence,4,4);
            Buffer.BlockCopy(BitConverter.GetBytes(sequence.Length-44),0,sequence,40,4);
            for(int n=0;n<plays;n++)Buffer.BlockCopy(data,44,sequence,44+n*(audio+gap),audio);
            return sequence;
        }

        public bool Play(Settings settings)
        {
            Stop();
            if(settings.TimerLevel==0 || settings.Alert==0)return true;
            try
            {
                var audio=Cue(settings.TimerTone,settings.TimerLevel,settings.TimerPlays);
                PlaybackSeconds=(audio.Length-44)/(double)BitConverter.ToInt32(audio,28);
                stream=new MemoryStream(audio,false);
                voice=new SoundPlayer(stream);
                voice.Load();
                voice.Play();elapsed.Restart();
                return true;
            }
            catch(Exception){Stop();return false;}
        }
        public void Stop()
        {
            PlaybackSeconds=0;
            if(voice!=null)
            {
                try{voice.Stop();}catch(InvalidOperationException){}
                voice.Dispose();voice=null;
            }
            if(stream!=null){stream.Dispose();stream=null;}
        }
        public void Dispose(){Stop();}
    }
}
