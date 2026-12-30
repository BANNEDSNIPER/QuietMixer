using System.Security.Cryptography;
using System.Text.Json;

namespace QuietMixer;

internal sealed class FootstepModel(float[] first,float[] second)
{
    public const int FileSize=1054;
    public const string Filename="footsteps-v1.json";
    const string Hash="AD8A312009037D311DA7A73BB62FE658837EC99E1C4FF3A40CA5D4B4250959FD";
    const string Url="https://raw.githubusercontent.com/BANNEDSNIPER/QuietMixer/45aab751647ee19afba484d44657bf8cc7e3f42e/models/"+Filename;
    static readonly HttpClient Client=new(){Timeout=TimeSpan.FromSeconds(30)};
    static string LocalPath=>Path.Combine(AppContext.BaseDirectory,"models",Filename);
    sealed record Weights(int Version,float[] First,float[] Second);

    public static FootstepModel Load(string path)
    {
        using var file=File.OpenRead(path);
        if(file.Length!=FileSize)throw new InvalidDataException("The model file has the wrong size.");
        byte[] bytes=new byte[FileSize];
        file.ReadExactly(bytes);
        return Read(bytes);
    }

    static FootstepModel Read(byte[] bytes)
    {
        if(!Convert.ToHexString(SHA256.HashData(bytes)).Equals(Hash,StringComparison.Ordinal))
            throw new InvalidDataException("The model checksum did not match.");
        var weights=JsonSerializer.Deserialize<Weights>(bytes);
        if(weights is not {Version:1, First.Length:84, Second.Length:26} ||
            !weights.First.Concat(weights.Second).All(float.IsFinite))
            throw new InvalidDataException("The model weights could not be read.");
        return new FootstepModel(weights.First,weights.Second);
    }

    public static FootstepModel? Installed()
    {
        try { return Load(LocalPath); }
        catch(IOException) { return null; }
        catch(InvalidDataException) { return null; }
        catch(UnauthorizedAccessException) { return null; }
        catch(JsonException) { return null; }
    }

    public static async Task<FootstepModel> Download(IProgress<int> progress,CancellationToken cancellation)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        var token=deadline.Token;
        using var response=await Client.GetAsync(Url,HttpCompletionOption.ResponseHeadersRead,token);
        response.EnsureSuccessStatusCode();
        using var stream=await response.Content.ReadAsStreamAsync(token);
        byte[] bytes=new byte[FileSize];
        int read=0;
        while(read<bytes.Length)
        {
            int count=await stream.ReadAsync(bytes.AsMemory(read,Math.Min(256,bytes.Length-read)),token);
            if(count==0)throw new EndOfStreamException("The model download was incomplete.");
            read+=count;
            progress.Report(read*100/FileSize);
        }
        if(await stream.ReadAsync(new byte[1],token)!=0)
            throw new InvalidDataException("The model download exceeded its expected size.");
        var result=Read(bytes);
        Directory.CreateDirectory(Path.GetDirectoryName(LocalPath)!);
        string temp=LocalPath+".tmp";
        try
        {
            await File.WriteAllBytesAsync(temp,bytes,token);
            File.Move(temp,LocalPath,true);
        }
        finally{if(File.Exists(temp))File.Delete(temp);}
        return result;
    }

    static float Feature(float e)=>Math.Clamp((MathF.Log10(Math.Max(e,1e-12f))+5)*.5f,-3,3);

    public (float Step,float Impact) Infer(ReadOnlySpan<float> bands,float attack)
    {
        Span<float> x=stackalloc float[6];
        for(int i=0;i<5;i++)x[i]=Feature(bands[i]);
        x[5]=Feature(attack);
        float step=second[12],impact=second[25];
        for(int j=0;j<12;j++)
        {
            int offset=j*7;
            float sum=first[offset+6];
            for(int i=0;i<6;i++)sum+=x[i]*first[offset+i];
            float h=MathF.Tanh(sum);
            step+=h*second[j];
            impact+=h*second[13+j];
        }
        return (1/(1+MathF.Exp(-step)),1/(1+MathF.Exp(-impact)));
    }
}
