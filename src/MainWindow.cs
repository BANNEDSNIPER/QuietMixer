using System.Drawing.Drawing2D;

namespace QuietMixer;

internal static class Theme
{
    public static readonly Color Bg = Color.FromArgb(22,25,27), Card = Color.FromArgb(31,35,38),
        Edge = Color.FromArgb(54,60,63), Text = Color.FromArgb(231,235,234),
        Muted = Color.FromArgb(151,161,162), Accent = Color.FromArgb(112,202,179),
        Active = Color.FromArgb(39,65,59);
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
    public float[] Bands = new float[8];
    public Response(){DoubleBuffered=true;BackColor=Theme.Card;}
    float Db(double f)
    {
        var z=System.Numerics.Complex.FromPolarCoordinates(1,-Math.Tau*f/48000);
        double db=0;
        for(int i=0;i<Bands.Length;i++)
        {
            double w=Math.Tau*Presets.Hz[i]/48000, a=Math.Pow(10,Bands[i]/40), alpha=Math.Sin(w)/(2*Presets.Q);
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
        float Y(float hz)=>Math.Clamp(mid-Db(hz)*scale,2,Height-3);
        using var grid=new Pen(Theme.Edge);
        foreach(int hz in Presets.Hz)g.DrawLine(grid,X(hz),3,X(hz),Height-4);
        g.DrawLine(grid,0,mid,Width,mid);
        var pts=Enumerable.Range(0,251).Select(i=>new PointF((Width-1)*i/250f,Y((float)(24*Math.Pow(20000.0/24,i/250.0))))).ToArray();
        using var area=new SolidBrush(Color.FromArgb(24,Theme.Accent));
        g.FillPolygon(area,[..pts,new PointF(Width,Height),new PointF(0,Height)]);
        using var pen=new Pen(Theme.Accent,2);g.DrawLines(pen,pts);
        using var dot=new SolidBrush(Theme.Text);
        foreach(int hz in Presets.Hz)g.FillEllipse(dot,X(hz)-3,Y(hz)-3,6,6);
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
        Caption(parent,name,20,y,322,22,10,false,true);
        c.Bounds=new(20,y+27,326,34);c.BackColor=Theme.Bg;c.ForeColor=Theme.Text;
        c.DropDownStyle=ComboBoxStyle.DropDownList;c.DropDownWidth=455;c.AccessibleName=name;
        parent.Controls.Add(c);
    }
    public MainWindow(bool play)
    {
        engine=new AudioEngine(()=>settings);
        Text="Quiet Mixer";Font=new Font("Segoe UI",10); BackColor=Theme.Bg; ForeColor=Theme.Text;
        StartPosition=FormStartPosition.CenterScreen;FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;
        AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new SizeF(96,96);ClientSize=new Size(972,608);
        Controls.Add(new WaveMark{Bounds=new(20,21,28,24)});
        Caption(this,"Quiet Mixer",58,10,224,44,16,true);
        var left=new Panel{Bounds=new(18,66,366,470),BackColor=Theme.Card};
        var right=new Panel{Bounds=new(396,66,558,470),BackColor=Theme.Card};
        Controls.AddRange([left,right]);
        int bx=396;
        foreach(string name in Presets.Curves.Keys.Append("Custom"))
        {
            var b=ButtonOn(this,name,bx,15,106,36);buttons[name]=b;b.Click+=(_,_)=>Choose(name);bx+=113;
        }
        Caption(left,"Playback",19,10,192,40,14,true);
        refresh=ButtonOn(left,"Refresh",244,14,102,33);refresh.Click+=(_,_)=>RefreshDevices();
        Picker(left,source,"Game output",61);
        Picker(left,dest,"Headphones",139);
        Picker(left,latency,"Buffer",217);
        latency.Items.AddRange(["50 ms","75 ms","100 ms","150 ms"]);latency.SelectedItem=settings.Latency+" ms";
        latency.SelectedIndexChanged+=(_,_)=>{settings.Latency=int.Parse(latency.Text.Split(' ')[0]);Save();};
        source.SelectedIndexChanged+=(_,_)=>DeviceChanged();dest.SelectedIndexChanged+=(_,_)=>DeviceChanged();
        Caption(left,"Headphone level",20,300,240,26,10,true);
        var levelLabel=Caption(left,settings.Level.ToString("0")+"%",260,300,86,26,10,true,false,true);
        var volume=new ConsoleSlider{Bounds=new(15,329,336,30),Value=(int)settings.Level,BackColor=Theme.Card,AccessibleName="Headphone level"};
        left.Controls.Add(volume);
        volume.ValueChanged+=(_,_)=>{settings.Level=volume.Value;levelLabel.Text=volume.Value+"%";Save();};
        focusTitle=Caption(left,"Step focus",20,361,190,25,10,true);
        focusValue=Caption(left,"",207,361,139,25,10,true,false,true);
        focusSlider=new ConsoleSlider{Bounds=new(15,387,336,30),Value=settings.FocusPercent,
            BackColor=Theme.Card,AccessibleName="Step focus",AccessibleDescription="Lift likely footsteps and lower competing sounds. Zero keeps the EQ alone."};
        left.Controls.Add(focusSlider);
        focusSlider.ValueChanged+=(_,_)=>{settings.FocusPercent=focusSlider.Value;UpdateFocus();Save();};
        Caption(left,"Output",20,419,178,25,10,false,true);
        readout=Caption(left,"—",200,419,146,25,10,false,true,true);
        var rail=new Panel{Bounds=new(22,450,322,7),BackColor=Theme.Edge};
        meter=new Panel{Bounds=new(0,0,0,7),BackColor=Theme.Accent};rail.Controls.Add(meter);left.Controls.Add(rail);
        Caption(right,"Equalizer",19,10,190,40,14,true);
        details=Caption(right,"",200,13,338,34,10,false,true,true);
        graph.Bounds=new(24,54,510,100);right.Controls.Add(graph);
        for(int i=0;i<Presets.Hz.Length;i++)
        {
            int j=i,y=168+i*36,hz=Presets.Hz[i];
            string label=hz<1000?hz+" Hz":(hz/1000f).ToString("0.#")+" kHz";
            Caption(right,label,20,y,83,30,10,false,true);
            var fader=new ConsoleSlider{Minimum=-10,Maximum=10,Bounds=new(98,y,356,30),BackColor=Theme.Card,AccessibleName=label};
            right.Controls.Add(fader);sliders.Add(fader);
            numbers.Add(Caption(right,"",458,y,78,30,10,true,false,true));
            fader.ValueChanged+=(_,_)=>
            {
                if(updating)return;
                var eq=settings.Eq.ToArray();eq[j]=fader.Value;settings.Custom=eq;
                Choose("Custom");
            };
        }
        status=Caption(this,"Stopped",20,548,740,44,10,false,true);
        start=ButtonOn(this,"Start playback",778,550,176,42);start.BackColor=Theme.Accent;start.ForeColor=Theme.Bg;
        start.Click+=(_,_)=>TogglePlayback();
        timer.Tick+=(_,_)=>ReadMeter();
        saveTimer.Tick+=(_,_)=>{saveTimer.Stop();if(!Store.Save(settings))status.Text="Settings could not be saved.";};
        engine.Fault+=message=>{if(IsHandleCreated&&!IsDisposed)BeginInvoke((Action)(()=>{engine.Stop();UpdateStatus("Audio stopped — "+message);}));};
        FormClosing+=(_,_)=>{timer.Stop();saveTimer.Stop();engine.Dispose();Store.Save(settings);};
        Choose(settings.Profile);RefreshDevices();
        if(play)Shown+=(_,_)=>TogglePlayback();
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
        details.Text=name switch{"Footsteps"=>"Low impacts and shoe detail","Clarity"=>"Upper mids and treble","Flat"=>"No EQ gain","Warm"=>"Fuller bass and softer highs",_=>"Saved custom EQ"};
        UpdateFocus();
        for(int i=0;i<sliders.Count;i++)
        {
            sliders[i].Value=(int)settings.Eq[i]; numbers[i].Text=settings.Eq[i].ToString("+0;-0;0")+" dB";
            sliders[i].AccessibleDescription=numbers[i].Text;
        }
        graph.Bands=settings.Eq;graph.Invalidate();updating=false;Save();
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
    }
    void UpdateStatus(string text)
    {
        UpdateFocus();
        status.Text=text;start.Text=engine.Running?"Stop playback":"Start playback";
        source.Enabled=dest.Enabled=latency.Enabled=refresh.Enabled=!engine.Running;
        held=0;lastFrames=0;quiet=0;meter.Width=0;readout.Text="—";timer.Enabled=engine.Running;
    }
    void Save(){if(!updating){saveTimer.Stop();saveTimer.Start();}}
}
