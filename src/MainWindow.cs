using System.Drawing.Drawing2D;

namespace QuietMixer;

internal static class Theme
{
    public static readonly string[] Names=["Graphite","Paper","Midnight","Ink","Sand","Frost"];
    public static Color Bg,Card,Edge,Text,Muted,Accent,Active;
    public static void Use(string name)
    {
        string[] palette=name switch
        {
            "Paper"=>["E9EEEB","FBFDFB","C4CEC8","192820","51635A","23755E","DCEFE6"],
            "Midnight"=>["121B2B","1A263A","394A64","EDF3FF","ADBBD2","94BEFF","2C4163"],
            "Ink"=>["1B1722","251F2D","493D54","F5EFFA","C2B2CD","D6A8F1","42304E"],
            "Sand"=>["EEE5D8","FCF7ED","D5C7B4","30271D","68584A","975629","F3DFC9"],
            "Frost"=>["E6EDF5","F8FBFF","BFCEDD","1C3048","4C6178","2A61A2","DCE9F8"],
            _=>["15171A","1C1F23","3A3E44","EDEFF1","A4ADB6","7FD6BE","2A3E3B"]
        };
        var colors=palette.Select(hex=>ColorTranslator.FromHtml("#"+hex)).ToArray();
        Bg=colors[0];Card=colors[1];Edge=colors[2];Text=colors[3];
        Muted=colors[4];Accent=colors[5];Active=colors[6];
    }
    static Theme()=>Use("Graphite");
}

internal static class Shape
{
    internal static GraphicsPath Round(Rectangle r, int radius)
    {
        var p = new GraphicsPath(); int d = radius*2;
        p.AddArc(r.X,r.Y,d,d,180,90); p.AddArc(r.Right-d,r.Y,d,d,270,90);
        p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90); p.AddArc(r.X,r.Bottom-d,d,d,90,90);
        p.CloseFigure(); return p;
    }
}


internal sealed class Response : Control
{
    const int Samples=161;
    readonly float[] from=new float[Samples], to=new float[Samples];
    readonly System.Windows.Forms.Timer motion=new(){Interval=16};
    readonly System.Diagnostics.Stopwatch elapsed=new();
    public Response(){DoubleBuffered=true;BackColor=Theme.Card;}
    float Progress => elapsed.IsRunning?1-MathF.Pow(1-Math.Clamp(elapsed.ElapsedMilliseconds/150f,0,1),3):1;
    public void SetBands(float[] bands)
    {
        float progress=Progress;
        for(int i=0;i<Samples;i++)
        {
            from[i]+=(to[i]-from[i])*progress;
            to[i]=Db(Frequency(i/(double)(Samples-1)),bands);
        }
        motion.Tick-=Animate;
        if(!IsHandleCreated || !SystemInformation.IsMenuAnimationEnabled){elapsed.Reset();Invalidate();return;}
        motion.Tick+=Animate;
        elapsed.Restart();
        motion.Start();
    }
    void Animate(object? sender,EventArgs e)
    {
        if(Progress>=1){motion.Stop();elapsed.Reset();}
        Invalidate();
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing)motion.Dispose();
        base.Dispose(disposing);
    }
    static double Frequency(double t)=>24*Math.Pow(20000.0/24,t);
    static float Db(double f,float[] bands)
    {
        var z=System.Numerics.Complex.FromPolarCoordinates(1,-Math.Tau*f/48000);
        double db=0;
        for(int i=0;i<bands.Length;i++)
        {
            double w=Math.Tau*Presets.Hz[i]/48000, a=Math.Pow(10,bands[i]/40), alpha=Math.Sin(w)/(2*Presets.Q);
            var v=1-2*Math.Cos(w)*z+z*z;
            var b=alpha*(1-z*z);
            db+=20*Math.Log10(((v+a*b)/(v+b/a)).Magnitude);
        }
        return (float)db;
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        float mid=Height/2f,scale=Height/32f;
        float X(float hz)=>(Width-1)*(float)(Math.Log(hz/24)/Math.Log(20000.0/24));
        using var grid=new Pen(Theme.Edge);
        foreach(int hz in Presets.Hz)g.DrawLine(grid,X(hz),3,X(hz),Height-4);
        g.DrawLine(grid,0,mid-10*scale,Width,mid-10*scale);
        g.DrawLine(grid,0,mid+10*scale,Width,mid+10*scale);
        g.DrawLine(grid,0,mid,Width,mid);
        float progress=Progress;
        var pts=new PointF[Samples];
        for(int i=0;i<Samples;i++)
            pts[i]=new PointF((Width-1)*i/(float)(Samples-1),
                Math.Clamp(mid-(from[i]+(to[i]-from[i])*progress)*scale,2,Height-3));
        using var area=new SolidBrush(Color.FromArgb(20,Theme.Accent));
        g.FillPolygon(area,[..pts,new PointF(Width,mid),new PointF(0,mid)]);
        using var pen=new Pen(Theme.Accent,2);g.DrawLines(pen,pts);
    }
}
internal sealed class MainWindow : Form
{
    readonly AudioSettings settings=Store.Load();
    readonly AudioEngine engine;
    readonly Response graph=new();
    readonly Dictionary<string,Button> buttons=new();
    readonly List<ConsoleSlider> sliders=new();
    readonly List<Label> numbers=new();
    readonly ComboBox source=new StudioCombo(),dest=new StudioCombo(),latency=new StudioCombo();
    readonly System.Windows.Forms.Timer timer=new(){Interval=120};
    readonly System.Windows.Forms.Timer saveTimer=new(){Interval=240};
    readonly Button start,refresh;
    readonly Label status,details,readout;
    readonly Panel meter;
    readonly ConsoleSlider focusSlider;
    readonly Label focusValue,focusTitle;
    readonly StudioCombo appearance=new();
    readonly Button checkUpdate,installUpdate;
    readonly Label updateStatus;
    readonly Panel aiPanel;
    readonly Button modelDownload,modelToggle,mixerTab,aiTab;
    readonly Label modelStatus,modelProgressText,modelActivity;
    readonly DownloadBar modelProgress;
    readonly CancellationTokenSource formLifetime=new();
    ReleaseUpdate? availableUpdate;
    List<(string Id,string Name)> devices=[];
    bool updating;
    static Label Caption(Control parent,string text,int x,int y,int w,int h,int size=10,bool bold=false,bool muted=false,bool right=false)
    {
        var l=new Label{Text=text,Font=new Font("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular),
            Bounds=new(x,y,w,h),TextAlign=right?ContentAlignment.MiddleRight:ContentAlignment.MiddleLeft,
            ForeColor=muted?Theme.Muted:Theme.Text,AutoEllipsis=true,UseMnemonic=false};
        parent.Controls.Add(l);return l;
    }
    static StudioButton ButtonOn(Control parent,string text,int x,int y,int w,int h)
    {
        var b=new StudioButton{Text=text,Bounds=new(x,y,w,h),BackColor=Theme.Card,ForeColor=Theme.Text,
            Font=new Font("Segoe UI Semibold",10),FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand};
        parent.Controls.Add(b);return b;
    }
    static void Picker(Control parent,ComboBox c,string name,int y)
    {
        Caption(parent,name,16,y,264,20,10,false,true);
        c.Bounds=new(16,y+20,264,28);c.BackColor=Theme.Bg;c.ForeColor=Theme.Text;
        c.DropDownStyle=ComboBoxStyle.DropDownList;c.DropDownWidth=455;c.AccessibleName=name;
        parent.Controls.Add(c);
    }
    public MainWindow(bool play,string? preview=null)
    {
        engine=new AudioEngine(()=>settings);
        Text="Quiet Mixer";Font=new Font("Segoe UI",10); BackColor=Theme.Bg; ForeColor=Theme.Text;
        StartPosition=FormStartPosition.CenterScreen;FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;
        AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new SizeF(96,96);ClientSize=new Size(864,552);
        Controls.Add(new WaveMark{Bounds=new(20,20,28,24)});
        Caption(this,"Quiet Mixer",56,12,136,40,16,true);
        mixerTab=ButtonOn(this,"Mixer",200,16,64,32);
        aiTab=ButtonOn(this,"AI",272,16,48,32);
        var left=new Panel{Bounds=new(20,64,296,372),BackColor=Theme.Card};
        var right=new Panel{Bounds=new(332,64,512,372),BackColor=Theme.Card};
        Controls.AddRange([left,right]);
        int bx=332;
        foreach(string name in Presets.Curves.Keys.Append("Custom"))
        {
            int width=name==Presets.QuietPeaks?96:76;
            var b=ButtonOn(this,name,bx,16,width,32);buttons[name]=b;b.Click+=(_,_)=>Choose(name);bx+=width+6;
        }
        Caption(left,"Playback",16,8,160,32,13,true);
        refresh=ButtonOn(left,"Refresh",200,8,80,32);refresh.Click+=(_,_)=>RefreshDevices();
        Picker(left,source,"Game output",48);
        Picker(left,dest,"Headphones",104);
        Picker(left,latency,"Buffer",160);
        latency.Items.AddRange(["50 ms","75 ms","100 ms","150 ms"]);latency.SelectedItem=settings.Latency+" ms";
        latency.SelectedIndexChanged+=(_,_)=>{settings.Latency=int.Parse(latency.Text.Split(' ')[0]);Save();};
        source.SelectedIndexChanged+=(_,_)=>DeviceChanged();dest.SelectedIndexChanged+=(_,_)=>DeviceChanged();
        Caption(left,"Headphone level",16,216,176,24,10);
        var levelLabel=Caption(left,settings.Level.ToString("0")+"%",200,216,80,24,10,true,false,true);
        var volume=new ConsoleSlider{Bounds=new(12,240,272,24),Value=(int)settings.Level,BackColor=Theme.Card,AccessibleName="Headphone level"};
        left.Controls.Add(volume);
        volume.ValueChanged+=(_,_)=>{settings.Level=volume.Value;levelLabel.Text=volume.Value+"%";Save();};
        focusTitle=Caption(left,"Step focus",16,268,132,24,10,true);
        focusValue=Caption(left,"",148,268,132,24,10,true,false,true);
        focusSlider=new ConsoleSlider{Bounds=new(12,292,272,24),Maximum=AudioSettings.MaximumFocus,Value=settings.FocusPercent,
            BackColor=Theme.Card,AccessibleName="Step focus",AccessibleDescription="Lift likely footsteps and lower competing sounds. Zero keeps the EQ alone."};
        left.Controls.Add(focusSlider);
        focusSlider.ValueChanged+=(_,_)=>{settings.FocusPercent=focusSlider.Value;UpdateFocus();Save();};
        Caption(left,"Output",16,324,128,24,10,false,true);
        readout=Caption(left,"—",144,324,136,24,10,false,true,true);
        var rail=new Panel{Bounds=new(16,352,264,4),BackColor=Theme.Edge};
        meter=new Panel{Bounds=new(0,0,0,7),BackColor=Theme.Accent};rail.Controls.Add(meter);left.Controls.Add(rail);
        Caption(right,"Equalizer",20,8,160,32,13,true);
        details=Caption(right,"",180,8,312,32,10,false,true,true);
        graph.Bounds=new(20,48,472,152);right.Controls.Add(graph);
        for(int i=0;i<Presets.Hz.Length;i++)
        {
            int j=i,x=16+i*60,hz=Presets.Hz[i];
            string label=hz<1000?hz+" Hz":(hz/1000f).ToString("0.#")+" kHz";
            var fader=new ConsoleSlider{Minimum=-10,Maximum=10,Vertical=true,Bounds=new(x+8,232,44,100),BackColor=Theme.Card,AccessibleName=label};
            right.Controls.Add(fader);sliders.Add(fader);
            var number=Caption(right,"",x,208,60,24,9,true);
            number.TextAlign=ContentAlignment.MiddleCenter;numbers.Add(number);
            Caption(right,label,x,332,60,24,9,false,true).TextAlign=ContentAlignment.MiddleCenter;
            fader.ValueChanged+=(_,_)=>
            {
                if(updating)return;
                var eq=settings.Eq.ToArray();eq[j]=fader.Value;settings.Custom=eq;
                Choose("Custom");
            };
        }
        status=Caption(this,"Stopped",20,448,632,40,10,false,true);
        start=ButtonOn(this,"Start playback",668,448,176,40);start.BackColor=Theme.Text;start.ForeColor=Theme.Bg;
        start.Click+=(_,_)=>TogglePlayback();
        Caption(this,"Theme",20,504,56,32,10,false,true);
        appearance.Bounds=new(80,506,124,30);
        appearance.AccessibleName="Theme";
        appearance.DropDownStyle=ComboBoxStyle.DropDownList;
        appearance.Items.AddRange(Theme.Names);
        appearance.SelectedItem=preview??settings.Appearance;
        appearance.SelectedIndexChanged+=(_,_)=>{
            settings.Appearance=(string)appearance.SelectedItem!;
            ApplyTheme(settings.Appearance);
            Save();
        };
        Controls.Add(appearance);
        checkUpdate=ButtonOn(this,"Check for update",520,504,160,32);
        installUpdate=ButtonOn(this,"Update",688,504,156,32);
        installUpdate.Enabled=false;
        updateStatus=Caption(this,"Version "+Updater.Current,216,504,292,32,9,false,true);
        checkUpdate.Click+=async (_,_)=>await CheckUpdate();
        installUpdate.Click+=async (_,_)=>await InstallUpdate();
        aiPanel=new Panel{Bounds=new(20,64,824,372),BackColor=Theme.Card,Visible=false};
        Controls.Add(aiPanel);
        Caption(aiPanel,"Adaptive Footsteps",24,16,450,36,16,true);
        Caption(aiPanel,"Local audio model",24,56,440,24,10,false,true);
        Caption(aiPanel,"Uses the Footsteps preset and Step focus level to adjust the EQ during playback.",24,88,764,28);
        Caption(aiPanel,"It lifts likely step detail and reduces competing frequencies during loud impacts.",24,116,764,28,10,false,true);
        modelStatus=Caption(aiPanel,"",24,168,760,28,11,true);
        modelProgress=new DownloadBar{Bounds=new(24,208,520,8),AccessibleName="Model download progress"};
        aiPanel.Controls.Add(modelProgress);
        modelProgressText=Caption(aiPanel,"",560,196,224,30,10,false,true);
        modelDownload=ButtonOn(aiPanel,"Download model",24,236,160,36);
        modelToggle=ButtonOn(aiPanel,"Enable AI",196,236,148,36);
        modelActivity=Caption(aiPanel,"",24,292,760,28,10);
        Caption(aiPanel,"Audio stays on this PC. Only the model file downloads from GitHub.",24,324,760,24,10,false,true);
        mixerTab.Click+=(_,_)=>ShowPage(false);
        aiTab.Click+=(_,_)=>ShowPage(true);
        modelDownload.Click+=async (_,_)=>await DownloadModel();
        modelToggle.Click+=(_,_)=>{settings.AdaptiveFootsteps=!settings.AdaptiveFootsteps;RefreshModelStatus();Save();};
        modelToggle.Enabled=false;
        timer.Tick+=(_,_)=>ReadMeter();
        saveTimer.Tick+=(_,_)=>{saveTimer.Stop();if(!Store.Save(settings))status.Text="Settings could not be saved.";};
        engine.Fault+=message=>{if(IsHandleCreated&&!IsDisposed)BeginInvoke((Action)(()=>{engine.Stop();UpdateStatus("Audio stopped — "+message);}));};
        FormClosing+=(_,_)=>{formLifetime.Cancel();timer.Stop();saveTimer.Stop();engine.Dispose();if(preview==null)Store.Save(settings);};
        if(preview==null)settings.Model=FootstepModel.Installed();
        Choose(preview==null?settings.Profile:"Footsteps");
        ApplyTheme(preview??settings.Appearance);
        ShowPage(false);
        RefreshModelStatus();
        if(preview==null)RefreshDevices();
        else
        {
            saveTimer.Stop();
            source.Items.Add("CABLE Input (VB-Audio)");source.SelectedIndex=0;
            dest.Items.Add("Stereo headphones");dest.SelectedIndex=0;
            saveTimer.Stop();
        }
        if(play)Shown+=(_,_)=>TogglePlayback();
    }
    void ShowPage(bool showAi)
    {
        aiPanel.Visible=showAi;
        graph.Parent!.Visible=!showAi;
        meter.Parent!.Parent!.Visible=!showAi;
        foreach(var button in buttons.Values)button.Visible=!showAi;
        DrawTabs();
        RefreshModelStatus();
    }
    void DrawTabs()
    {
        bool showAi=aiPanel.Visible;
        aiTab.BackColor=showAi?Theme.Active:Theme.Card;
        mixerTab.BackColor=showAi?Theme.Card:Theme.Active;
        aiTab.ForeColor=showAi?Theme.Accent:Theme.Text;
        mixerTab.ForeColor=showAi?Theme.Text:Theme.Accent;
    }
    bool downloading;
    async Task DownloadModel()
    {
        if(downloading || settings.Model!=null)return;
        downloading=true;
        modelDownload.Enabled=false;
        modelStatus.Text="Downloading model…";
        modelProgress.Value=0;
        modelProgressText.Text="0%";
        try
        {
            var progress=new Progress<int>(percent=>{
                if(IsDisposed || !downloading)return;
                modelProgress.Value=percent;
                modelProgressText.Text=percent+"%";
            });
            settings.Model=await FootstepModel.Download(progress,formLifetime.Token);
            if(IsDisposed)return;
            settings.AdaptiveFootsteps=true;
            Save();
        }
        catch(Exception ex) when(ex is IOException or InvalidDataException or HttpRequestException or OperationCanceledException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            if(!IsDisposed)MessageBox.Show(this,ex.Message,"Model download failed");
        }
        finally
        {
            downloading=false;
            if(!IsDisposed)RefreshModelStatus();
        }
    }
    void RefreshModelStatus()
    {
        if(downloading)return;
        bool installed=settings.Model!=null;
        modelStatus.Text=installed?"Model downloaded":"Model not downloaded";
        modelProgress.Value=installed?100:0;
        modelProgressText.Text=installed?"Verified · 1 KB":"1 KB download";
        modelDownload.Enabled=!installed;
        modelToggle.Enabled=installed;
        modelToggle.Text=settings.AdaptiveFootsteps && installed?"Disable AI":"Enable AI";
        UpdateModelActivity();
    }
    void UpdateModelActivity()
    {
        modelActivity.Text=settings.Model==null?"Download the model to enable adaptive EQ":
            !settings.AdaptiveFootsteps?"AI off":
            settings.Profile!="Footsteps"?"Select the Footsteps preset to use AI":
            settings.FocusPercent==0?"Raise Step focus above 0% to use AI":
            !engine.Running?"Ready · Start playback":
            quiet>16?"Ready · Waiting for game audio":
            engine.ImpactActivity>.12f?"Working · Reducing loud impact frequencies":
            engine.Activity>.2f?"Working · Bringing out step detail":
            engine.AdaptiveFrames>0?"Working · Listening for footsteps":"Ready · Waiting for game audio";
    }
    void ApplyTheme(string name)
    {
        var oldMuted=Theme.Muted;
        Theme.Use(name);
        void Paint(Control parent)
        {
            foreach(Control child in parent.Controls)
            {
                bool muted=child.ForeColor==oldMuted;
                child.BackColor=child is ComboBox or WaveMark?Theme.Bg:
                    child is Label?parent.BackColor:Theme.Card;
                child.ForeColor=muted?Theme.Muted:Theme.Text;
                Paint(child);
                child.Invalidate();
            }
        }
        BackColor=Theme.Bg; ForeColor=Theme.Text;
        Paint(this);
        meter.Parent!.BackColor=Theme.Edge;
        meter.BackColor=Theme.Accent;
        start.BackColor=Theme.Text;start.ForeColor=Theme.Bg;
        foreach(var entry in buttons)
        {
            entry.Value.BackColor=entry.Key==settings.Profile?Theme.Active:Theme.Card;
            entry.Value.ForeColor=entry.Key==settings.Profile?Theme.Accent:Theme.Text;
        }
        UpdateFocus();
        DrawTabs();
    }
    async Task CheckUpdate()
    {
        checkUpdate.Enabled=installUpdate.Enabled=false;
        availableUpdate=null;
        updateStatus.Text="Checking GitHub…";
        try
        {
            availableUpdate=await Updater.Check();
            updateStatus.Text=availableUpdate==null?"You're up to date":"Version "+availableUpdate.Version+" available";
        }
        catch(Exception ex){updateStatus.Text="Check failed";MessageBox.Show(this,ex.Message,"Quiet Mixer");}
        finally{checkUpdate.Enabled=true;installUpdate.Enabled=availableUpdate!=null;}
    }
    async Task InstallUpdate()
    {
        if(availableUpdate==null)return;
        checkUpdate.Enabled=installUpdate.Enabled=false;
        updateStatus.Text="Downloading update…";
        try
        {
            await Updater.Stage(availableUpdate,Path.GetFullPath(Environment.ProcessPath!));
            if(!Store.Save(settings))throw new IOException("Could not save your settings.");
            Updater.Restart(engine.Running,availableUpdate.Hash);
            Close();
        }
        catch(Exception ex)
        {
            updateStatus.Text="Update failed";
            MessageBox.Show(this,ex.Message,"Quiet Mixer");
            checkUpdate.Enabled=installUpdate.Enabled=true;
        }
    }
    void Choose(string name)
    {
        updating=true;settings.Profile=name;
        settings.Eq=(name=="Custom"?settings.Custom:Presets.Curves[name]).ToArray();
        foreach(var entry in buttons)
        {
            entry.Value.BackColor=entry.Key==name?Theme.Active:Theme.Card;
            entry.Value.ForeColor=entry.Key==name?Theme.Accent:Theme.Text;
        }
        details.Text=name switch{"Footsteps"=>"Low impacts and shoe detail","Clarity"=>"Upper mids and treble","Flat"=>"No EQ gain","Warm"=>"Fuller bass and softer highs",Presets.QuietPeaks=>"Instant peak reduction · Fast recovery",_=>"Saved custom EQ"};
        UpdateFocus();
        UpdateModelActivity();
        for(int i=0;i<sliders.Count;i++)
        {
            sliders[i].Value=(int)settings.Eq[i]; numbers[i].Text=settings.Eq[i].ToString("+0;-0;0")+" dB";
            sliders[i].AccessibleDescription=numbers[i].Text;
        }
        graph.SetBands(settings.Eq);updating=false;Save();
    }
    void UpdateFocus()
    {
        bool enabled=settings.Profile=="Footsteps";
        focusSlider.Enabled=enabled;
        focusValue.Text=enabled?(settings.FocusPercent==0?"Off":settings.FocusPercent+"%"):"Footsteps only";
        focusValue.ForeColor=enabled?Theme.Text:Theme.Muted;
        focusTitle.ForeColor=enabled?Theme.Text:Theme.Muted;
    }
    private sealed record DeviceItem(string Id,string Name) { public override string ToString()=>Name; }
    private void RefreshDevices()
    {
        if(engine.Running) { UpdateStatus("Stop playback before refreshing devices."); return; }
        try { devices=AudioEngine.Devices(); } catch(Exception ex) { devices=[]; UpdateStatus("Device enumeration failed: "+ex.Message); }
        updating=true; source.Items.Clear(); dest.Items.Clear();
        foreach(var d in devices) { source.Items.Add(new DeviceItem(d.Id,d.Name)); dest.Items.Add(new DeviceItem(d.Id,d.Name)); }
        int a=devices.FindIndex(d=>d.Id==settings.SourceId), b=devices.FindIndex(d=>d.Id==settings.OutputId);
        if(a<0) a=devices.FindIndex(d=>d.Name.Contains("Cable Input",StringComparison.OrdinalIgnoreCase)
            && d.Name.Contains("VB-Audio",StringComparison.OrdinalIgnoreCase));
        if(a<0) a=devices.FindIndex(d=>d.Name.Contains("Cable Input",StringComparison.OrdinalIgnoreCase));
        if(b<0) b=devices.FindIndex(d=>d.Name.Contains("headh",StringComparison.OrdinalIgnoreCase) && d.Name.Contains("Realtek",StringComparison.OrdinalIgnoreCase));
        if(b<0) b=devices.FindIndex(d=>d.Name.Contains("Speakers (Realtek",StringComparison.OrdinalIgnoreCase));
        if(b<0) b=devices.FindIndex(d=>!d.Name.Contains("Cable",StringComparison.OrdinalIgnoreCase)&&!d.Name.Contains("Virtual",StringComparison.OrdinalIgnoreCase)&&!d.Name.Contains("Steam",StringComparison.OrdinalIgnoreCase)&&!d.Name.Contains("Voicemeeter",StringComparison.OrdinalIgnoreCase));
        source.SelectedIndex=a; dest.SelectedIndex=b; updating=false; DeviceChanged();
    }

    void DeviceChanged()
    {
        if(updating)return;
        settings.SourceId=(source.SelectedItem as DeviceItem)?.Id??"";
        settings.OutputId=(dest.SelectedItem as DeviceItem)?.Id??"";
        Save();
    }
    void TogglePlayback()
    {
        if(engine.Running){engine.Stop();UpdateStatus("Stopped");return;}
        if(source.SelectedIndex<0||dest.SelectedIndex<0||settings.SourceId==settings.OutputId)
        {UpdateStatus("Choose different devices for game output and headphones.");return;}
        try{engine.Start(settings.SourceId,settings.OutputId);UpdateStatus("Playing");}
        catch(Exception ex){UpdateStatus("Could not start — "+ex.Message);}
    }
    float held;
    long lastFrames;
    int quiet;
    void ReadMeter()
    {
        if(focusSlider.Enabled)focusTitle.ForeColor=engine.Activity>.12f?Theme.Accent:Theme.Text;
        float peak=engine.Peak;
        held=Math.Max(peak,held*.73f);
        float db=20*MathF.Log10(Math.Max(held,.000001f));
        meter.Width=(int)(meter.Parent!.Width*Math.Clamp((db+60)/60,0,1));
        readout.Text=db<=-60?"—":db.ToString("0.0")+" dBFS";
        long frames=engine.CapturedFrames;
        quiet=frames==lastFrames || peak<.000001f ?quiet+1:0;
        lastFrames=frames;
        status.Text=quiet>16?"Playing   /   Waiting for audio from "+source.Text:
            "Playing   /   "+settings.Profile+"   /   "+settings.Latency+" ms buffer";
        if(aiPanel.Visible)UpdateModelActivity();
    }
    void UpdateStatus(string text)
    {
        UpdateFocus();
        status.Text=text;start.Text=engine.Running?"Stop playback":"Start playback";
        source.Enabled=dest.Enabled=latency.Enabled=refresh.Enabled=!engine.Running;
        held=0;lastFrames=0;quiet=0;meter.Width=0;readout.Text="—";timer.Enabled=engine.Running;
        UpdateModelActivity();
    }
    void Save(){if(!updating){saveTimer.Stop();saveTimer.Start();}}
}
