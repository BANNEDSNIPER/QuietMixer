using NAudio.Dsp;

namespace QuietMixer;

// Overlap-add the *change* to the EQ signal. The delayed dry path is always
// present, including at zero strength and when no event is detected.
internal sealed class StepFocus
{
    readonly int channels, bits, n, hop, bins;
    readonly float[] dry, delta, window, power, background, recent, mask, gain;
    readonly Complex[][] spectra;
    readonly float binWidth, dt, track, smooth;
    int position, age, consecutive;
    float focus, strength, lowMemory, highMemory, cooldown;
    float impactFocus;
    long adaptiveFrames;
    public int Delay => n;
    public float Activity => focus * strength;
    public float ImpactActivity => Volatile.Read(ref impactFocus);
    public long AdaptiveFrames => Interlocked.Read(ref adaptiveFrames);

    public StepFocus(int rate, int channels)
    {
        this.channels=channels;
        bits=Math.Clamp((int)Math.Round(Math.Log2(rate*.01067)),8,11);
        n=1<<bits; hop=n/4; bins=n/2+1;
        binWidth=rate/(float)n; dt=hop/(float)rate;
        track=1-MathF.Exp(-dt/.18f); smooth=1-MathF.Exp(-dt/.007f);
        dry=new float[n*channels]; delta=new float[dry.Length];
        spectra=Enumerable.Range(0,channels).Select(_=>new Complex[n]).ToArray();
        window=new float[n];
        for(int i=0;i<n;i++)window[i]=.5f-.5f*MathF.Cos(2*MathF.PI*i/n);
        power=new float[bins]; background=new float[bins]; recent=new float[bins];
        mask=new float[bins]; gain=new float[bins];
    }

    public void Frame(float[] samples,int start,float amount,FootstepModel? model)
    {
        int p=position*channels;
        for(int c=0;c<channels;c++)
        {
            float input=samples[start+c];
            samples[start+c]=dry[p+c]+delta[p+c];
            dry[p+c]=input; delta[p+c]=0;
        }
        position=(position+1)&(n-1);
        if(position%hop!=0)return;
        strength+=Math.Clamp(amount-strength,-dt/.025f,dt/.025f);
        if(strength>0) Analyze(model);
        else if(age>0)
        {
            age=consecutive=0; focus=lowMemory=highMemory=cooldown=impactFocus=0;
            Array.Clear(recent); Array.Clear(background); Array.Clear(mask);
        }
    }

    static float Unit(float x)=>Math.Clamp(x,0,1);
    static float Rise(float x,float a,float b)=>Unit((x-a)/(b-a));
    void Analyze(FootstepModel? model)
    {
        Array.Clear(power);
        for(int c=0;c<channels;c++)
        {
            var band=spectra[c];
            for(int i=0;i<n;i++)
            {
                band[i].X=window[i]*dry[((position+i)&(n-1))*channels+c];
                band[i].Y=0;
            }
            FastFourierTransform.FFT(true,bits,band);
            for(int k=0;k<bins;k++)
                power[k]+=band[k].X*band[k].X+band[k].Y*band[k].Y;
        }

        // Require a new low impact and new upper-mid detail close in time.
        // Compare individual frequencies with the recent bed, so a steady
        // loud sound at another frequency need not hide the onset.
        float low=0,high=0,lowBed=0,highBed=0,air=0,attack=0,total=0;
        Span<float> bands=stackalloc float[5];
        bands.Clear();
        for(int k=0;k<bins;k++)
        {
            float hz=k*binWidth;
            float energy=power[k]*(k==0||k==bins-1?1f:2f)/(.375f*channels);
            recent[k]+=smooth*(energy-recent[k]);
            float bed=background[k];
            float extra=Math.Max(0,recent[k]-1.65f*bed-1e-10f);
            if(model!=null)
                bands[hz<94?0:hz<=405?1:hz<1100?2:hz<=5000?3:4]+=extra;
            total+=energy;
            attack+=Math.Max(0,energy-2*bed);
            if(hz>=90 && hz<=405) {low+=extra; lowBed+=bed;}
            if(hz>=1100 && hz<=5000) {high+=extra; highBed+=bed;}
            if(hz>6200)air+=extra;
            float weight=Math.Max(Rise(hz,60,150)*(1-Rise(hz,320,600)),
                                  Rise(hz,750,1550)*(1-Rise(hz,3900,5700)));
            float novel=Rise(recent[k]/(bed+1e-10f),1.35f,4);
            mask[k]+=(weight*novel-mask[k])*(novel>mask[k]?.65f:.085f);
            background[k]+=track*(recent[k]-bed);
        }
        lowMemory=Math.Max(lowMemory*.88f,low/(lowBed+1.0e-7f));
        highMemory=Math.Max(highMemory*.88f,high/(highBed+2.5e-8f));
        float score=MathF.Sqrt(Rise(lowMemory,.10f,.85f)*Rise(highMemory,.085f,.65f));
        // Ignore very loud or treble-heavy events. Never mute the stream.
        if(attack>.015f || air>high*2+low*.45f+1e-6f)cooldown=.075f;
        cooldown=Math.Max(0,cooldown-dt);
        // A hard cut into a lone tone can leak into many bins for one
        // window. Require a meaningful contribution from both regions.
        if(age<24 || cooldown>0 || low+high<1e-7f ||
            low<.035f*high || high<.009f*low)score=0;
        if(age<24)age++;
        consecutive=score>.1f?Math.Min(3,consecutive+1):0;
        if(consecutive<3)score=0;
        if(model!=null)
        {
            Interlocked.Increment(ref adaptiveFrames);
            var (step,impact)=model.Infer(bands,attack);
            score*=Rise(step,.22f,.80f);
            float target=Rise(impact,.40f,.9f)*Rise(attack,.003f,.018f);
            if(age<24)target=0;
            impactFocus+=(target-impactFocus)*(target>impactFocus?.58f:.035f);
        }
        else impactFocus=0;
        focus+=(score-focus)*(score>focus?.58f:.048f);
        if(focus<.004f)focus=0;
        if(impactFocus<.004f)impactFocus=0;
        if(focus==0 && impactFocus==0)return;

        // One real gain per frequency shared by both ears, with no panning,
        // phase rotation or crossfeed. Above 100%, increase the lift while
        // keeping background attenuation at the existing maximum.
        float lift=7*(1-Rise(attack,.0018f,.013f));
        float duck=5*Rise(total,.000025f,.0012f);
        for(int k=0;k<bins;k++)
        {
            float m=(mask[Math.Max(0,k-1)]+4*mask[k]+mask[Math.Min(bins-1,k+1)])/6;
            float db=focus*(strength*lift*m-Math.Min(1,strength)*duck*(1-m));
            if(impactFocus>0)
            {
                float hz=k*binWidth;
                float rumble=1-Rise(hz,130,460);
                float bed=Rise(hz,420,650)*(1-Rise(hz,850,1500));
                float airCut=Rise(hz,4300,6800);
                // Leave the main footstep detail band with more headroom.
                float excess=Math.Max(0,recent[k]-background[k]);
                float prominence=Rise(excess,.000015f,.00032f);
                float cut=Math.Max(8*rumble,Math.Max(4*bed,5*airCut))*(.25f+.75f*prominence);
                db-=impactFocus*Math.Min(1,strength)*cut;
            }
            gain[k]=MathF.Pow(10,db/20)-1;
        }
        for(int c=0;c<channels;c++)
        {
            var band=spectra[c];
            for(int i=0;i<n;i++)
            {
                float g=gain[Math.Min(i,n-i)];
                band[i].X*=g; band[i].Y*=g;
            }
            FastFourierTransform.FFT(false,bits,band);
            // Four overlapping Hann windows have a squared sum of 1.5.
            for(int i=0;i<n;i++)
                delta[((position+i)&(n-1))*channels+c]+=band[i].X*window[i]*(2f/3);
        }
    }
}
