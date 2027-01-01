namespace QuietMixer;

internal static class PeakGuardChecks
{
    public static bool Run(List<string> log)
    {
        const int rate=48000, onset=4800, end=9600;
        var source=new float[rate*2];
        for(int i=0;i<rate;i++)
        {
            float detail=.022f*MathF.Sin(MathF.Tau*7800*i/rate);
            float impact=i>=onset && i<end?.85f*MathF.Cos(MathF.Tau*65*(i-onset)/rate):0;
            source[2*i]=detail+impact;
            source[2*i+1]=.4f*source[2*i];
        }
        var samples=(float[])source.Clone();
        var guard=new PeakGuard(rate,2);
        for(int i=0;i<rate;i++)guard.Process(samples,2*i,true);
        double first=20*Math.Log10(Math.Abs(samples[2*onset]/source[2*onset]));
        double during=20*Math.Log10(samples[(2*onset)..(2*end)].Max(Math.Abs)/source[(2*onset)..(2*end)].Max(Math.Abs));
        double Detail(float[] data)
        {
            double sum=0;
            for(int i=onset+1920;i<end-480;i++)
                sum+=data[2*i]*Math.Sin(Math.Tau*7800*i/rate);
            return Math.Abs(sum);
        }
        double preservation=20*Math.Log10(Detail(samples)/Detail(source));
        var quietError=Enumerable.Range(0,2*onset).Max(i=>Math.Abs(samples[i]-source[i]));
        var recovered=Enumerable.Range(2*(end+rate*28/1000),2*480).Max(i=>Math.Abs(samples[i]-source[i]));
        float stereoError=Enumerable.Range(0,rate).Max(i=>Math.Abs(samples[2*i+1]-.4f*samples[2*i]));
        log.Add($"Quiet Peaks first sample {first:F2} dB, burst peak {during:F2} dB, simultaneous high-frequency detail {preservation:F2} dB");
        log.Add($"Quiet error {quietError:G}, error 28 ms after burst {recovered:G}, stereo error {stereoError:G}");
        return first<-10 && during<-10 && preservation>-3.5 && quietError<1e-6 &&
            recovered<.0007 && stereoError<1e-6;
    }
}
