namespace QuietMixer;

internal static class FocusChecks
{
    const int Rate=48000, Onset=24000;
    static float Tone(int i,int hz)=>(float)Math.Sin(Math.Tau*i*hz/Rate);
    static float Step(int t)
    {
        if(t<0 || t>9600)return 0;
        float envelope=Math.Min(1,t/384f)*MathF.Exp(-t/3600f);
        return envelope*(.022f*Tone(t,200)+.009f*Tone(t,2400)+.004f*Tone(t,3300));
    }
    static float[] Render(float[] input,int percent,out float peakActivity,FootstepModel? model=null)
    {
        var settings=new AudioSettings{Level=70,FocusPercent=percent,AdaptiveFootsteps=model!=null,Model=model};
        var p=new Processor(Rate,2,()=>settings);
        float[] x=new float[input.Length+p.Delay*2],block=new float[2*241];
        input.CopyTo(x,0); peakActivity=0;
        for(int i=0;i<x.Length;i+=block.Length)
        {
            int count=Math.Min(x.Length-i,block.Length);
            Array.Copy(x,i,block,0,count);
            p.Process(block,count/2);
            if(i>Rate*.6)peakActivity=Math.Max(peakActivity,p.Activity);
            Array.Copy(block,0,x,i,count);
        }
        return x[(2*p.Delay)..];
    }
    public static bool CheckAdaptive(FootstepModel model,List<string> log)
    {
        var mix=new float[Rate*2];
        for(int i=0;i<Rate;i++)
        {
            float bed=.065f*Tone(i,800);
            mix[2*i]=bed+Step(i-Onset);
            mix[2*i+1]=bed*.5f+.5f*Step(i-Onset);
        }
        var flat=Render(mix,0,out _);
        var steps=Render(mix,100,out _,model);
        double stepLift=Db(steps,2400,0,Onset+480)-Db(flat,2400,0,Onset+480);
        double bedChange=Db(steps,800,0,16000)-Db(flat,800,0,16000);
        for(int i=Onset;i<Rate;i++)
        {
            int t=i-Onset;
            float envelope=Math.Min(t/96f,1)*MathF.Exp(-t/2800f);
            float impact=envelope*(.64f*Tone(t,70)+.24f*Tone(t,180)+.17f*Tone(t,650)+
                .19f*Tone(t,3700)+.19f*Tone(t,7200));
            mix[2*i]+=impact;
            mix[2*i+1]+=.5f*impact;
        }
        var baseline=Render(mix,100,out _);
        var adaptive=Render(mix,100,out _,model);
        double rumble=Db(adaptive,70,0,Onset+350)-Db(baseline,70,0,Onset+350);
        double detail=Db(adaptive,2400,0,Onset+350)-Db(baseline,2400,0,Onset+350);
        double stereoError=adaptive.Where((x,i)=>i%2==0).Select((x,i)=>Math.Abs(x*.5f-adaptive[2*i+1])).Max();
        log.Add($"Step detail {stepLift:F2} dB, steady bed {bedChange:F2} dB");
        log.Add($"Mixed impact rumble {rumble:F2} dB, step detail {detail:F2} dB, channel ratio error {stereoError:G}");
        return stepLift>2 && Math.Abs(bedChange)<.05 && rumble<-2 && detail>rumble+2 &&
            stereoError<.00001 && adaptive.All(v=>float.IsFinite(v)&&Math.Abs(v)<=1);
    }
    static double Db(float[] x,int hz,int channel,int start)
    {
        double a=0,b=0;
        for(int i=start;i<start+2400;i++)
        {
            double phase=Math.Tau*i*hz/Rate;
            a+=x[2*i+channel]*Math.Cos(phase);
            b+=x[2*i+channel]*Math.Sin(phase);
        }
        return 10*Math.Log10(a*a+b*b+1e-20);
    }
    public static bool Run(List<string> log)
    {
        bool ok=true;
        float[] mix=new float[Rate*2];
        for(int i=0;i<Rate;i++)
        {
            float bed=.08f*Tone(i,800);
            mix[2*i]=bed+Step(i-Onset);
            mix[2*i+1]=bed+.3f*Step(i-Onset-13);
        }
        float[] before=Render(mix,0,out _), after=Render(mix,80,out float active);
        var standard=Render(mix,100,out _);
        var maximum=Render(mix,200,out float maxActivity);
        double extraLift=Db(maximum,2400,0,Onset+480)-Db(standard,2400,0,Onset+480);
        double extraDuck=Db(maximum,800,0,Onset+480)-Db(standard,800,0,Onset+480);
        log.Add($"200% vs 100%: scuff {extraLift:+0.00;-0.00} dB, background {extraDuck:+0.00;-0.00} dB");
        ok &= extraLift>3 && Math.Abs(extraDuck)<.2 && maxActivity>1;
        ok &= maximum.All(x=>float.IsFinite(x)&&Math.Abs(x)<=1f);
        log.Add($"Step focus at 80%, mixed transient, peak activity {active:F2}");
        foreach(int hz in new[]{200,2400,800})
        {
            double Change(int c,int start)=>Db(after,hz,c,start)-Db(before,hz,c,start);
            double l=Change(0,Onset+480),r=Change(1,Onset+480);
            log.Add($"{hz} Hz change L {l:F2} dB R {r:F2} dB");
            ok &= (hz==800?l < -1.5:l>1.5) && Math.Abs(l-r)<.45;
            if(hz==800)
            {
                log.Add($"Bed before {Change(0,16000):F3} dB, after {Change(0,43000):F3} dB");
                ok &= Math.Abs(Change(0,16000))<.01 && Math.Abs(Change(0,43000))<.05;
            }
        }
        for(int i=0;i<Rate;i++)
        {
            mix[2*i]=Step(i-Onset);
            mix[2*i+1]=.3f*Step(i-Onset-13);
        }
        var panned=Render(mix,80,out active);
        double best=double.MaxValue; int lag=0;
        for(int j=-30;j<=30;j++)
        {
            double err=0;
            for(int i=Onset;i<Onset+7200;i++)
                err+=Math.Pow(.3*panned[i*2]-panned[2*(i+j)+1],2);
            if(err<best){best=err;lag=j;}
        }
        log.Add($"Stereo lag {lag} samples, expected 13, activity {active:F3}");
        ok &= lag==13 && active>.35f;
        var rng=new Random(71);
        foreach(string kind in new[]{"silence","steady noise","loud burst","single bass tone","single treble tone"})
        {
            for(int i=0;i<Rate;i++)
            {
                float noise=(float)(rng.NextDouble()*2-1);
                float value=kind switch{
                    "steady noise"=>noise*.015f,
                    "loud burst" when i>=Onset && i<Onset+3600=>noise*.65f,
                    "single bass tone" when i>=Onset=>.03f*Tone(i-Onset,180),
                    "single treble tone" when i>=Onset=>.03f*Tone(i-Onset,3000),
                    _=>0};
                mix[2*i]=mix[2*i+1]=value;
            }
            var output=Render(mix,80,out active);
            log.Add($"{kind} peak activity {active:F3}");
            ok &= active<.1f && output.All(x=>float.IsFinite(x)&&Math.Abs(x)<=1f);
        }
        return ok;
    }
}
