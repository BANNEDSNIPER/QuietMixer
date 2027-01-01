using NAudio.CoreAudioApi;
using NAudio.Dsp;
using NAudio.Wave;

namespace QuietMixer;

public static class Presets
{
    public const string QuietPeaks = "Quiet Peaks";
    public static readonly int[] Hz=[55,140,260,500,1100,2300,4200,9000];
    public static readonly Dictionary<string,float[]> Curves = new()
    {
        ["Footsteps"]=[-4,4,3,-1,2,4,2,0],
        ["Clarity"]=[-2,-1,0,-1,1,3,3,1],
        ["Warm"]=[2,3,1,0,0,-1,-2,-1],
        ["Flat"]=new float[Hz.Length],
        [QuietPeaks]=new float[Hz.Length]
    };
    public const float Q=1.15f;
}

public sealed class AudioSettings
{
    public const int MaximumFocus = 200;
    public int SchemaVersion { get; set; } = 5;
    public float Level { get; set; } = 65;
    public int FocusPercent { get; set; } = 80;
    public string Appearance { get; set; } = "Graphite";
    public bool AdaptiveFootsteps { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    internal FootstepModel? Model { get; set; }
    public float[] Eq { get; set; } = Presets.Curves["Footsteps"].ToArray();
    public string Profile { get; set; } = "Footsteps";
    public float[] Custom { get; set; } = Presets.Curves["Footsteps"].ToArray();
    public string SourceId { get; set; } = "";
    public string OutputId { get; set; } = "";
    public int Latency { get; set; } = 50;
}

public sealed class Processor
{
    readonly int rate, channels, ramp;
    readonly Func<AudioSettings> settings;
    readonly StepFocus focus;
    readonly PeakGuard peakGuard;
    public int Delay => focus.Delay;
    public float Activity => focus.Activity;
    public float ImpactActivity => focus.ImpactActivity;
    public long AdaptiveFrames => focus.AdaptiveFrames;
    BiQuadFilter[][] filters;
    BiQuadFilter[][]? previous;
    float[] current;
    float level;
    int fade;
    public Processor(int rate, int channels, Func<AudioSettings> settings)
    {
        this.rate=rate; this.channels=channels; this.settings=settings;
        current=settings().Eq; level=settings().Level/100; ramp=Math.Max(1,rate/60);
        filters=Build(current); focus=new StepFocus(rate,channels);peakGuard=new PeakGuard(rate,channels);
    }
    BiQuadFilter[][] Build(float[] eq)
    {
        var bank=new BiQuadFilter[channels][];
        for(int c=0;c<channels;c++)
            bank[c]=Enumerable.Range(0,eq.Length).Where(i=>eq[i]!=0)
                .Select(i=>BiQuadFilter.PeakingEQ(rate,Math.Min(Presets.Hz[i],rate*.45f),Presets.Q,eq[i])).ToArray();
        return bank;
    }
    static float Apply(BiQuadFilter[] bank,float value)
    {
        foreach(var filter in bank)value=filter.Transform(value);
        return value;
    }
    public void Process(float[] samples,int frames)
    {
        var s=settings();
        var requested=s.Eq;
        if(fade==0 && !ReferenceEquals(current,requested))
        {
            previous=filters; current=requested; filters=Build(current); fade=ramp;
        }
        float target=Math.Clamp(s.Level/100,0,1);
        float amount=s.Profile=="Footsteps"?Math.Clamp(s.FocusPercent,0,AudioSettings.MaximumFocus)*.01f:0;
        var model=s.AdaptiveFootsteps?s.Model:null;
        bool quietPeaks=s.Profile==Presets.QuietPeaks;
        float change=1f/Math.Max(1,rate/100);
        for(int f=0;f<frames;f++)
        {
            int p=f*channels;
            level+=Math.Clamp(target-level,-change,change);
            float mix=fade/(float)ramp, peak=0;
            for(int c=0;c<channels;c++)
            {
                float x=samples[p+c], y=Apply(filters[c],x);
                if(fade>0)y+=mix*(Apply(previous![c],x)-y);
                samples[p+c]=y;
            }
            focus.Frame(samples,p,amount,model);
            peakGuard.Process(samples,p,quietPeaks);
            for(int c=0;c<channels;c++)
            {
                samples[p+c]*=level;
                peak=Math.Max(peak,Math.Abs(samples[p+c]));
            }
            if(fade>0 && --fade==0)previous=null;
            // Linked guard against numeric overload.
            if(peak>1f) for(int c=0;c<channels;c++) samples[p+c]/=peak;
        }
    }
}

public sealed class AudioEngine : IDisposable
{
    private GameCapture? capture;
    private WasapiOut? output;
    private PlaybackQueue? buffer;
    public int Starves => buffer?.Starves ?? 0;
    public int Overruns => buffer?.Overruns ?? 0;
    public int QueueMs => buffer?.DepthMs ?? 0;
    private MMDevice? sourceDevice, outputDevice;
    private Processor? processor;
    public float Activity => processor?.Activity ?? 0;
    public float ImpactActivity => processor?.ImpactActivity ?? 0;
    public long AdaptiveFrames => processor?.AdaptiveFrames ?? 0;
    private readonly Func<AudioSettings> settings;
    private float[] scratch = [];
    private volatile bool stopping;
    private long capturedFrames;
    public float Peak => BitConverter.Int32BitsToSingle(Interlocked.Exchange(ref meter,0));
    int meter;
    public long CapturedFrames => Interlocked.Read(ref capturedFrames);
    public event Action<string>? Fault;
    public bool Running => capture != null && !stopping;
    public AudioEngine(Func<AudioSettings> settings) { this.settings = settings; }
    public static List<(string Id, string Name)> Devices()
    {
        using var e = new MMDeviceEnumerator();
        return e.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)
            .Select(d => (d.ID, d.FriendlyName)).ToList();
    }
    public void Start(string sourceId, string outputId)
    {
        if (sourceId == outputId) throw new ArgumentException("Choose different source and listening devices to avoid feedback.");
        Stop();
        stopping = false;
        Interlocked.Exchange(ref capturedFrames, 0);
        try
        {
            using var e = new MMDeviceEnumerator();
            sourceDevice = e.GetDevice(sourceId); outputDevice = e.GetDevice(outputId);
            capture = new GameCapture(sourceDevice);
            var format = capture.WaveFormat;
            bool isFloat = format.Encoding == WaveFormatEncoding.IeeeFloat ||
                (format is WaveFormatExtensible ex && ex.SubFormat == new Guid("00000003-0000-0010-8000-00aa00389b71"));
            bool isPcm = format.Encoding == WaveFormatEncoding.Pcm ||
                (format is WaveFormatExtensible ep && ep.SubFormat == new Guid("00000001-0000-0010-8000-00aa00389b71"));
            if (!(isFloat && format.BitsPerSample == 32) && !(isPcm && (format.BitsPerSample == 16 || format.BitsPerSample == 24 || format.BitsPerSample == 32)))
                throw new NotSupportedException("This endpoint format is unsupported: " + format);
            int channels = format.Channels, bytes = format.BitsPerSample / 8;
            processor = new Processor(format.SampleRate, channels, settings);
            WaveFormat floatFormat = channels > 2
                ? new WaveFormatExtensible(format.SampleRate, 32, channels)
                : WaveFormat.CreateIeeeFloatWaveFormat(format.SampleRate, channels);
            buffer = new PlaybackQueue(floatFormat, Math.Max(30, settings().Latency-20));
            output = new WasapiOut(outputDevice, AudioClientShareMode.Shared, true, 25);
            output.Init(buffer);
            capture.DataAvailable += (_, e) =>
            {
                if (stopping || buffer == null || processor == null) return;
                try
                {
                    int frames = e.BytesRecorded / (bytes * channels), count = frames * channels;
                    Interlocked.Add(ref capturedFrames, frames);
                    if (scratch.Length < count) scratch = new float[count];
                    for (int i = 0, k = 0; i < count; i++, k += bytes)
                    {
                        var a = e.Buffer;
                        scratch[i] = isFloat ? BitConverter.ToSingle(a,k) : bytes == 2 ? BitConverter.ToInt16(a,k) / 32768f :
                            bytes == 3 ? ((a[k] | a[k+1] << 8 | a[k+2] << 16) << 8 >> 8) / 8388608f : BitConverter.ToInt32(a,k) / 2147483648f;
                        if (!float.IsFinite(scratch[i])) scratch[i] = 0;
                    }
                    processor.Process(scratch, frames);
                    float peak=0;
                    for(int i=0;i<count;i++)peak=Math.Max(peak,Math.Abs(scratch[i]));
                    if(peak>BitConverter.Int32BitsToSingle(Volatile.Read(ref meter))) Interlocked.Exchange(ref meter,BitConverter.SingleToInt32Bits(peak));
                    buffer.Push(scratch,frames);
                }
                catch (Exception ex) { if (!stopping) Fault?.Invoke(ex.Message); }
            };
            capture.RecordingStopped += (_, e) => { if (!stopping && e.Exception != null) Fault?.Invoke(e.Exception.Message); };
            output.PlaybackStopped += (_, e) => { if (!stopping && e.Exception != null) Fault?.Invoke(e.Exception.Message); };
            output.Play(); capture.StartRecording();
        }
        catch { Stop(); throw; }
    }
    public void Stop()
    {
        stopping = true;
        try { capture?.StopRecording(); } catch { }
        try { output?.Stop(); } catch { }
        capture?.Dispose(); output?.Dispose(); sourceDevice?.Dispose(); outputDevice?.Dispose();
        capture = null; output = null; buffer = null; processor = null; sourceDevice = null; outputDevice = null;
    }
    public void Dispose() => Stop();
}


