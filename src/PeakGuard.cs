namespace QuietMixer;

// Linked peak control. Complementary bands sum to the input at unity gain.
// Only a band whose amplitude crosses the knee is turned down.
internal sealed class PeakGuard
{
    readonly float[] lowState, bodyState, low, mid, high;
    readonly float lowCoefficient, bodyCoefficient, release;
    float lowGain=1, midGain=1, highGain=1, masterGain=1, blend;

    public PeakGuard(int rate,int channels)
    {
        lowState=new float[channels];bodyState=new float[channels];
        low=new float[channels];mid=new float[channels];high=new float[channels];
        lowCoefficient=1-MathF.Exp(-MathF.Tau*260/rate);
        bodyCoefficient=1-MathF.Exp(-MathF.Tau*3100/rate);
        release=1-MathF.Exp(-1/(rate*.006f));
    }

    static float Limit(float peak,float ceiling)
    {
        float knee=ceiling*.72f;
        if(peak<=knee)return 1;
        float span=ceiling-knee, excess=peak-knee;
        // Continuous slope through the knee and a bounded output peak.
        return (knee+span*excess/(span+excess))/peak;
    }

    float Follow(float previous,float target)=>target<previous?target:previous+(target-previous)*release;

    public void Process(float[] samples,int offset,bool enabled)
    {
        if(!enabled && blend==0)return;
        blend=enabled?1:Math.Max(0,blend-release);
        float lowPeak=0,midPeak=0,highPeak=0;
        for(int c=0;c<low.Length;c++)
        {
            float x=samples[offset+c];
            lowState[c]+=lowCoefficient*(x-lowState[c]);
            bodyState[c]+=bodyCoefficient*(x-bodyState[c]);
            low[c]=lowState[c];mid[c]=bodyState[c]-lowState[c];high[c]=x-bodyState[c];
            lowPeak=Math.Max(lowPeak,Math.Abs(low[c]));
            midPeak=Math.Max(midPeak,Math.Abs(mid[c]));
            highPeak=Math.Max(highPeak,Math.Abs(high[c]));
        }
        lowGain=Follow(lowGain,Limit(lowPeak,.115f));
        midGain=Follow(midGain,Limit(midPeak,.19f));
        highGain=Follow(highGain,Limit(highPeak,.15f));
        float peak=0;
        for(int c=0;c<low.Length;c++)
            peak=Math.Max(peak,Math.Abs(low[c]*lowGain+mid[c]*midGain+high[c]*highGain));
        masterGain=Follow(masterGain,Limit(peak,.24f));
        for(int c=0;c<low.Length;c++)
        {
            float x=samples[offset+c];
            float guarded=(low[c]*lowGain+mid[c]*midGain+high[c]*highGain)*masterGain;
            samples[offset+c]=x+blend*(guarded-x);
        }
        if(blend==0)
        {
            Array.Clear(lowState);Array.Clear(bodyState);
            lowGain=midGain=highGain=masterGain=1;
        }
    }
}
