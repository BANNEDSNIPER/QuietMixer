using System.Text.Json;
using NAudio.Wave;
using NAudio.CoreAudioApi;

namespace QuietMixer;

internal static class Program
{
    private sealed class SilentStream : IWaveProvider
    {
        public WaveFormat WaveFormat { get; } = new(48000, 16, 2);
        public int Read(byte[] buffer, int offset, int count)
        {
            Array.Clear(buffer, offset, count);
            return count;
        }
    }
    [STAThread]
    static void Main(string[] args)
    {
        if(args is ["--model-test",var modelReport])
        {
            var log=new List<string>();
            try
            {
                var model=FootstepModel.Download(new Progress<int>(),CancellationToken.None).GetAwaiter().GetResult();
                if(FootstepModel.Installed()==null)throw new IOException("Downloaded model could not be loaded.");
                bool ok=FocusChecks.CheckAdaptive(model,log);
                log.Add(ok?"PASS":"FAIL");
                Environment.ExitCode=ok?0:1;
            }
            catch(Exception ex){log.Add(ex.Message);Environment.ExitCode=1;}
            File.WriteAllLines(modelReport,log);
            return;
        }
        if(args is ["--apply-update",var parent,var playback,var hash] && int.TryParse(parent,out int oldId))
        {
            Updater.Apply(oldId,playback=="play",hash);
            return;
        }
        if(args is ["--check-update-test",var reportPath])
        {
            try
            {
                var release=Updater.Check().GetAwaiter().GetResult();
                File.WriteAllText(reportPath,release==null?"Up to date":release.Version.ToString());
            }
            catch(Exception ex){File.WriteAllText(reportPath,ex.Message);Environment.ExitCode=1;}
            return;
        }
        if (args.Length == 2 && args[0] == "--list-devices")
        {
            try { File.WriteAllLines(args[1], AudioEngine.Devices().Select(d => d.Name + " | " + d.Id)); }
            catch (Exception ex) { File.WriteAllText(args[1], ex.ToString()); }
            return;
        }
        if (args.Length == 2 && args[0] == "--audio-test")
        {
            string report = "";
            try
            {
                var d = AudioEngine.Devices();
                var src = d.First(x => x.Name.Contains("Cable Input", StringComparison.OrdinalIgnoreCase)
                    && x.Name.Contains("VB-Audio", StringComparison.OrdinalIgnoreCase));
                var dst = d.First(x => x.Name.Contains("headh", StringComparison.OrdinalIgnoreCase) && x.Name.Contains("Realtek"));
                var s = new AudioSettings { Level = 0, Latency=50, AdaptiveFootsteps=true, Model=FootstepModel.Installed() };
                using var engine = new AudioEngine(() => s);
                string? fault = null;
                engine.Fault += m => fault = m;
                engine.Start(src.Id, dst.Id);
                // Keep the source endpoint active with digital silence for loopback testing.
                using var enumerator = new MMDeviceEnumerator();
                using var testDevice = enumerator.GetDevice(src.Id);
                using var silence = new WasapiOut(testDevice, AudioClientShareMode.Shared, true, 100);
                silence.Init(new SilentStream());
                silence.Play();
                int engaged=0, ticks=0;
                var watch=System.Diagnostics.Stopwatch.StartNew();
                while(watch.ElapsedMilliseconds<12000)
                {
                    Thread.Sleep(20);
                    ticks++;
                    if(engine.Activity>.12f)engaged++;
                }
                int gaps=engine.Starves, over=engine.Overruns, queue=engine.QueueMs;
                long frames = engine.CapturedFrames;
                silence.Stop();
                engine.Stop();
                report = $"Source: {src.Name}\nOutput: {dst.Name}\nCaptured frames: {frames}\nUnderruns: {gaps}, overruns: {over}, depth: {queue} ms\nFault: {fault ?? "none"}\n";
                report+=$"Focus active on {engaged} of {ticks} checks\n";
                Environment.ExitCode = fault == null && frames > 400000 && gaps == 0 && over == 0 ? 0 : 1;
            }
            catch (Exception ex) { report += ex.ToString(); Environment.ExitCode = 1; }
            File.WriteAllText(args[1], report);
            return;
        }

        if(args.Length==2 && args[0]=="--eq-test")
        {
            var results=new List<string>(); bool ok=true;
            foreach(int rate in new[]{44100,48000,96000})
            foreach(var curve in Presets.Curves)
            foreach(int hz in Presets.Hz)
            {
                var s=new AudioSettings{Profile=curve.Key,Eq=curve.Value,Level=100};
                var processor=new Processor(rate,2,()=>s);
                var x=new float[rate+2*processor.Delay]; double dry=0,wet=0;
                for(int i=0;i<rate/2;i++)
                {
                    float v=.015f*MathF.Sin(2*MathF.PI*hz*i/rate);
                    x[2*i]=v; x[2*i+1]=.25f*v;
                    if(i>=rate/4)dry+=v*v;
                }
                processor.Process(x,x.Length/2);
                for(int i=rate/4+processor.Delay;i<rate/2+processor.Delay;i++)
                {
                    wet+=x[2*i]*x[2*i];
                    ok &= Math.Abs(x[2*i]*.25f-x[2*i+1])<1e-5;
                }
                double db=10*Math.Log10(wet/dry);
                ok &= double.IsFinite(db) && Math.Abs(db)<12;
                if(curve.Key=="Flat")ok &= Math.Abs(db)<.01;
                if(curve.Key=="Footsteps" && (hz==140||hz==260||hz==2300))ok &= db>2;
                if(rate==48000 && curve.Key=="Footsteps")results.Add($"{hz} Hz  {db:F2} dB");
            }
            var test=new AudioSettings{Level=100};
            var imp=new float[8192];
            imp[100]=.5f; imp[101]=0; imp[135]=.5f;
            var proc=new Processor(48000,2,()=>test);
            proc.Process(imp,imp.Length/2);
            int pos=100+proc.Delay*2;
            ok &= imp[pos]!=0 && imp[pos+35]!=0 && imp[pos+1]==0;
            for(int i=pos;i+35<imp.Length;i+=2)ok &= Math.Abs(imp[i]-imp[i+35])<.00001f;
            results.Add("Static EQ and stereo checks: "+(ok?"PASS":"FAIL"));
            ok &= FocusChecks.Run(results);
            ok &= PeakGuardChecks.Run(results);
            results.Add(ok?"PASS":"FAIL"); File.WriteAllLines(args[1],results); Environment.ExitCode=ok?0:1;
            return;
        }
        ApplicationConfiguration.Initialize();
        if(args is ["--theme-preview",var output])
        {
            using var sheet=new Bitmap(1320,1380);
            using var canvas=Graphics.FromImage(sheet);
            canvas.Clear(Color.FromArgb(34,37,43));
            using var title=new Font("Segoe UI Semibold",19);
            for(int i=0;i<Theme.Names.Length;i++)
            {
                string name=Theme.Names[i];
                using var window=new MainWindow(false,name);
                window.FormBorderStyle=FormBorderStyle.None;
                window.ShowInTaskbar=false;
                window.StartPosition=FormStartPosition.Manual;
                window.Location=new Point(-10000,-10000);
                using var bitmap=new Bitmap(window.ClientSize.Width,window.ClientSize.Height);
                window.Show();
                window.Update();
                window.DrawToBitmap(bitmap,new Rectangle(Point.Empty,bitmap.Size));
                int x=20+i%2*650,y=12+i/2*456;
                canvas.DrawString(name,title,Brushes.White,x,y);
                canvas.DrawImage(bitmap,new Rectangle(x,y+38,630,403));
            }
            sheet.Save(output,System.Drawing.Imaging.ImageFormat.Png);
            return;
        }
        using var instance=new Mutex(true,"QuietMixer-"+Environment.UserName,out bool first);
        if(!first)return;
        using var main=new MainWindow(args.Contains("--play"));
        int cleanup=Array.IndexOf(args,"--cleanup-update");
        if(cleanup>=0 && cleanup+1<args.Length && int.TryParse(args[cleanup+1],out int helper))
            main.Shown+=async (_,_)=>await Updater.Cleanup(helper);
        Application.Run(main);
    }
}

internal static class Store
{
    private static string PathName => Path.Combine(AppContext.BaseDirectory,"quietmixer-settings.json");
    public static AudioSettings Load()
    {
        try
        {
            var s=JsonSerializer.Deserialize<AudioSettings>(File.ReadAllText(PathName))??new();
            if(s.SchemaVersion!=5 || s.Custom.Length!=Presets.Hz.Length)
            {
                s.Profile="Footsteps";s.Custom=Presets.Curves["Footsteps"].ToArray();
            }
            s.SchemaVersion=5;
            s.Custom=s.Custom.Select(v=>Math.Clamp(v,-10,10)).ToArray();
            if(s.Profile!="Custom" && !Presets.Curves.ContainsKey(s.Profile))s.Profile="Footsteps";
            s.Eq=(s.Profile=="Custom"?s.Custom:Presets.Curves[s.Profile]).ToArray();
            s.Level=Math.Clamp(s.Level,0,100);
            s.FocusPercent=Math.Clamp(s.FocusPercent,0,AudioSettings.MaximumFocus);
            if(!Theme.Names.Contains(s.Appearance))s.Appearance="Graphite";
            if(s.Latency is not (50 or 75 or 100 or 150))s.Latency=75;
            return s;
        }
        catch {return new();}
    }
    public static bool Save(AudioSettings s)
    {
        try
        {
            File.WriteAllText(PathName+".tmp",JsonSerializer.Serialize(s,new JsonSerializerOptions{WriteIndented=true}));
            File.Move(PathName+".tmp",PathName,true);return true;
        }
        catch {return false;}
    }
}
