using System;
using System.Diagnostics;
using System.IO;
using System.Media;
using System.Reflection;

namespace HardwareBar
{
    internal enum FeedbackCue { Open, Back, Pin }

    // One short, preloaded sound per gesture. Interaction sounds yield to timer alerts.
    internal sealed class FeedbackPlayer : IDisposable
    {
        readonly SoundPlayer[] voices=new SoundPlayer[3];
        readonly Stopwatch interval=new Stopwatch();
        int lastLevel=-1;
        internal static byte[] Sample(FeedbackCue cue,int level)
        {
            var name="HardwareBar."+cue+".wav";
            byte[] sample;
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            {
                if(stream==null)throw new InvalidDataException("Missing interface sound.");
                using(var reader=new BinaryReader(stream))sample=reader.ReadBytes((int)stream.Length);
            }
            if(sample.Length<44 || BitConverter.ToInt32(sample,40)!=sample.Length-44 ||
                BitConverter.ToInt16(sample,34)!=16)throw new InvalidDataException("Unexpected audio format.");
            int gain=Math.Max(0,Math.Min(100,level));
            for(int i=44;i+1<sample.Length;i+=2)
            {
                int n=BitConverter.ToInt16(sample,i)*gain/100;
                sample[i]=unchecked((byte)n);sample[i+1]=unchecked((byte)(n>>8));
            }
            return sample;
        }
        internal void Play(FeedbackCue cue,int level)
        {
            if(level<=0 || (interval.IsRunning && interval.ElapsedMilliseconds<80))return;
            try
            {
                if(lastLevel!=level){Dispose();lastLevel=level;}
                int i=(int)cue;
                if(voices[i]==null)
                {
                    var voice=new SoundPlayer(new MemoryStream(Sample(cue,level),false));
                    voice.Load();voices[i]=voice;
                }
                voices[i].Play();interval.Restart();
            }
            catch(Exception){Dispose();}
        }
        public void Dispose()
        {
            for(int i=0;i<voices.Length;i++)
            {
                if(voices[i]==null)continue;
                var stream=voices[i].Stream;
                voices[i].Dispose();voices[i]=null;
                if(stream!=null)stream.Dispose();
            }
        }
    }
}
