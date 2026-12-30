using System.Diagnostics;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;

namespace QuietMixer;

internal sealed record ReleaseUpdate(Version Version, Uri Download, string Hash, long Size);

internal static class Updater
{
    const string Repository="BANNEDSNIPER/QuietMixer";
    const string AssetName="QuietMixer-win-x64.exe";
    const long MaximumBytes=128*1024*1024;
    static readonly HttpClient Client=new(){Timeout=TimeSpan.FromMinutes(3)};
    public static Version Current { get; }=new(typeof(Updater).Assembly.GetName().Version!.ToString(3));

    static Updater()
    {
        Client.DefaultRequestHeaders.UserAgent.ParseAdd("QuietMixer/"+Current);
    }

    public static async Task<ReleaseUpdate?> Check()
    {
        using var data=await Client.GetFromJsonAsync<JsonDocument>(
            $"https://api.github.com/repos/{Repository}/releases/latest");
        var release=data!.RootElement;
        string tag=release.GetProperty("tag_name").GetString()??"";
        if(!Version.TryParse(tag.TrimStart('v'),out var version) || version<=Current)return null;
        foreach(var asset in release.GetProperty("assets").EnumerateArray())
        {
            if(asset.GetProperty("name").GetString()!=AssetName)continue;
            var size=asset.GetProperty("size").GetInt64();
            string digest=asset.TryGetProperty("digest",out var property)?property.GetString()??"":"";
            string url=$"https://github.com/{Repository}/releases/download/{tag}/{AssetName}";
            if(size<=0 || size>MaximumBytes || digest.Length!=71 ||
                !digest.StartsWith("sha256:",StringComparison.Ordinal) || !digest[7..].All(Uri.IsHexDigit) ||
                asset.GetProperty("browser_download_url").GetString()!=url)
                throw new InvalidDataException("GitHub returned invalid update details.");
            return new(version,new Uri(url),digest[7..],size);
        }
        throw new InvalidDataException("This release has no in-app update file.");
    }

    static string DirectoryFor(string target)=>Path.Combine(Path.GetDirectoryName(target)!,".quietmixer-update");
    static string Payload(string target)=>Path.Combine(DirectoryFor(target),"incoming.exe");
    public static async Task Stage(ReleaseUpdate release,string target)
    {
        if(!Path.GetFileName(target).Equals("QuietMixer.exe",StringComparison.OrdinalIgnoreCase))
            throw new IOException("The updater expects the original filename, QuietMixer.exe.");
        Directory.CreateDirectory(DirectoryFor(target));
        string path=Payload(target);
        try
        {
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(3));
            using var response=await Client.GetAsync(release.Download,HttpCompletionOption.ResponseHeadersRead,timeout.Token);
            response.EnsureSuccessStatusCode();
            await using(var input=await response.Content.ReadAsStreamAsync(timeout.Token))
            await using(var output=new FileStream(path,FileMode.Create,FileAccess.Write,FileShare.None,65536,true))
            {
                byte[] buffer=new byte[65536];
                long received=0;
                int read;
                while((read=await input.ReadAsync(buffer.AsMemory(),timeout.Token))>0)
                {
                    received+=read;
                    if(received>release.Size)throw new InvalidDataException("Update exceeds its published size.");
                    await output.WriteAsync(buffer.AsMemory(0,read),timeout.Token);
                }
                if(received!=release.Size)throw new InvalidDataException("The update download is incomplete.");
            }
            await using var file=File.OpenRead(path);
            var digest=Convert.ToHexString(await SHA256.HashDataAsync(file,timeout.Token));
            if(!digest.Equals(release.Hash,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The download did not match GitHub's checksum.");
        }
        catch { TryDelete(path);throw; }
    }

    static Process Run(string executable,params string[] arguments)
    {
        var start=new ProcessStartInfo(executable){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(executable)!};
        foreach(string argument in arguments)start.ArgumentList.Add(argument);
        return Process.Start(start)??throw new IOException("Could not launch Quiet Mixer.");
    }

    public static void Restart(bool playing,string hash)
    {
        string target=Environment.ProcessPath!;
        string helper=Path.Combine(DirectoryFor(target),"apply.exe");
        File.Copy(target,helper,true);
        using var process=Run(helper,"--apply-update",Environment.ProcessId.ToString(),playing?"play":"stop",hash);
    }

    public static void Apply(int previousId,bool playing,string hash)
    {
        string folder=Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        if(Path.GetFileName(folder)!=".quietmixer-update")return;
        string target=Path.Combine(Path.GetDirectoryName(folder)!,"QuietMixer.exe");
        string backup=Path.Combine(folder,"previous.exe");
        bool replaced=false;
        try
        {
            Process? previous=null;
            try { previous=Process.GetProcessById(previousId); } catch(ArgumentException) { }
            using(previous)
                if(previous!=null && !previous.WaitForExit(10000))
                    throw new IOException("Quiet Mixer is still running. Close it and try again.");
            using(var payload=File.OpenRead(Payload(target)))
                if(!Convert.ToHexString(SHA256.HashData(payload)).Equals(hash,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The staged update checksum changed.");
            File.Replace(Payload(target),target,backup);
            replaced=true;
            using var next=Run(target,playing?"--play":"--updated","--cleanup-update",Environment.ProcessId.ToString());
        }
        catch(Exception ex)
        {
            if(replaced)File.Move(backup,target,true);
            MessageBox.Show("The update could not be installed. "+ex.Message,"Quiet Mixer");
            try { using var original=Run(target,playing?"--play":"--updated"); }
            catch(IOException) { }
        }
    }

    public static async Task Cleanup(int helperId)
    {
        string folder=DirectoryFor(Environment.ProcessPath!);
        try
        {
            using var helper=Process.GetProcessById(helperId);
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await helper.WaitForExitAsync(timeout.Token);
        }
        catch(ArgumentException) { }
        catch(OperationCanceledException) { return; }
        TryDelete(Path.Combine(folder,"apply.exe"));
        TryDelete(Path.Combine(folder,"previous.exe"));
        try { Directory.Delete(folder); } catch(IOException) { } catch(UnauthorizedAccessException) { }
    }

    static void TryDelete(string path)
    {
        try { File.Delete(path); } catch(IOException) { } catch(UnauthorizedAccessException) { }
    }
}
