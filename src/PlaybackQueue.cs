using NAudio.CoreAudioApi;
using NAudio.Wave;
using System.Runtime.InteropServices;

namespace QuietMixer;

// Receive loopback packets on the endpoint's clock instead of waking on a long timer.
internal sealed class GameCapture(MMDevice device) : WasapiCapture(device,true,30)
{
    protected override AudioClientStreamFlags GetAudioClientStreamFlags() =>
        base.GetAudioClientStreamFlags() | AudioClientStreamFlags.Loopback;
}

// Render and capture endpoints run on independent clocks. Keep a small queue,
// correcting drift gradually instead of periodically dropping all queued sound.
internal sealed class PlaybackQueue : IWaveProvider
{
    public WaveFormat WaveFormat { get; }
    readonly int channels,rate,capacity,target;
    readonly float[] ring;
    readonly object sync=new();
    int head, count;
    double phase, filtered;
    bool ready;
    public int Starves {get;private set;}
    public int Overruns {get;private set;}
    public int DepthMs { get { lock(sync) return count*1000/rate; } }
    public PlaybackQueue(WaveFormat format,int ms)
    {
        WaveFormat=format; channels=format.Channels; rate=format.SampleRate;
        capacity=rate; target=rate*ms/1000; ring=new float[capacity*channels];
    }
    public void Push(float[] input,int frames)
    {
        lock(sync)
        {
            if(frames>capacity) throw new InvalidOperationException("Input packet too large.");
            if(count+frames>capacity)
            {
                int skip=count+frames-capacity;
                head=(head+skip)%capacity; count-=skip; Overruns++;
            }
            int pos=(head+count)%capacity, first=Math.Min(frames,capacity-pos);
            Array.Copy(input,0,ring,pos*channels,first*channels);
            if(first<frames) Array.Copy(input,first*channels,ring,0,(frames-first)*channels);
            count+=frames;
        }
    }
    public int Read(byte[] buffer,int offset,int length)
    {
        var dest=MemoryMarshal.Cast<byte,float>(buffer.AsSpan(offset,length));
        lock(sync)
        {
            int frames=dest.Length/channels;
            if(!ready)
            {
                if(count<target+frames+1) { dest.Clear(); return length; }
                ready=true; filtered=0;
            }
            double error=(count-frames-target)/(double)rate;
            filtered+=Math.Min(1,frames/(rate*.5))*(error-filtered);
            double step=1+Math.Clamp(filtered*.16,-.002,.002);
            if(count>target+frames+rate/12) step=1.01;
            for(int f=0; f<frames; f++)
            {
                if(count<2)
                {
                    dest[(f*channels)..].Clear(); ready=false; Starves++;
                    count=0; phase=0; break;
                }
                int a=head*channels,b=((head+1)%capacity)*channels;
                for(int c=0;c<channels;c++)
                    dest[f*channels+c]=ring[a+c]+(float)phase*(ring[b+c]-ring[a+c]);
                phase+=step;
                int consumed=(int)phase; phase-=consumed;
                head=(head+consumed)%capacity; count-=consumed;
            }
        }
        return length;
    }
}
