using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace PisaDeck;

public record Asset(string Name,string? Digest,long Size,[property:JsonPropertyName("browser_download_url")]string Url);
public record Release([property:JsonPropertyName("tag_name")]string Tag,string? Body,
    [property:JsonPropertyName("published_at")]DateTime Published, bool Draft,bool Prerelease,Asset[] Assets)
{
    public const string Repo="https://github.com/CCryptog/PisaDeck";
    public const string PluginRepo=Repo+"-Plugins";
    public const string SdkPage=Repo+"-SDK/releases/latest";
    public static string Current=>"v"+typeof(Release).Assembly.GetName().Version!.ToString(3);

    // The historical v0.2.0 tag predates the version reset.
    public bool Newer => !Draft && !Prerelease && Tag != "v0.2.0" && Version.TryParse(Tag.TrimStart('v'),out var version)
        && version>Version.Parse(Current[1..]);
    public bool Notify(Settings options)=>Newer && options.Skip!=Tag;
    public IEnumerable<Asset> Plugins => Assets.Where(x=>x.Name.StartsWith("PisaDeck.Plugin.")&&x.Name.EndsWith(".zip"));

    public static bool IsCatalogAsset(Asset asset) =>
        asset.Name.StartsWith("PisaDeck.Plugin.",StringComparison.Ordinal) && asset.Name.EndsWith(".zip",StringComparison.Ordinal)
        && asset.Url.StartsWith(PluginRepo+"/releases/download/",StringComparison.Ordinal)
        && asset.Digest != null && asset.Size is > 0 and <= 16*1024*1024;

}

public sealed class ReleaseClient
{
    readonly HttpClient http;
    readonly TimeProvider clock;
    readonly string home;
    readonly SemaphoreSlim gate=new(1,1);
    readonly Dictionary<string,(DateTimeOffset Until,Release? Value)> cache=[];
    readonly Dictionary<string,DateTimeOffset> pauses=[];
    readonly Dictionary<string,int> failures=[];

    public ReleaseClient(HttpClient http,string home,TimeProvider? clock=null)
    {
        this.http=http;
        this.home=home;
        this.clock=clock??TimeProvider.System;
        http.DefaultRequestHeaders.UserAgent.ParseAdd("PisaDeck/"+Release.Current[1..]);
    }

    public Task<Release?> Latest()=>Fetch("PisaDeck");
    public Task<Release?> Catalog()=>Fetch("PisaDeck-Plugins");

    async Task<Release?> Fetch(string repo)
    {
        await gate.WaitAsync();
        try
        {
            if(cache.TryGetValue(repo,out var entry) && entry.Until>clock.GetUtcNow())return entry.Value;
            using var response=await Request($"https://api.github.com/repos/CCryptog/{repo}/releases/latest","api");
            var value=response.StatusCode==HttpStatusCode.NotFound?null:await response.Content.ReadFromJsonAsync<Release>();
            cache[repo]=(clock.GetUtcNow().AddMinutes(5),value);
            return value;
        }
        finally {gate.Release();}
    }

    public async Task Download(Asset asset)
    {
        if(!Release.IsCatalogAsset(asset)) throw new InvalidDataException("发布附件来源、大小或摘要无效");
        await gate.WaitAsync();
        try
        {
            using var response=await Request(asset.Url,"asset");
            Extension.Install(await response.Content.ReadAsByteArrayAsync(),asset.Digest!);
        }
        finally {gate.Release();}
    }

    static HttpRequestException Limited(DateTimeOffset until) =>
        new($"GitHub 请求已限流，请在本地时间 {until.ToLocalTime():MM-dd HH:mm:ss} 后重试。");

    async Task<HttpResponseMessage> Request(string url,string scope)
    {
        var path=Path.Combine(home,$"github-{scope}-retry.txt");
        if(!pauses.TryGetValue(scope,out var until))
        {
            try
            {
                if(File.Exists(path) && long.TryParse(File.ReadAllText(path),out var stamp) &&
                    stamp is >0 and <=253402300799)until=DateTimeOffset.FromUnixTimeSeconds(stamp);
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException) { }
            pauses[scope]=until;
        }
        if(until>clock.GetUtcNow())throw Limited(until);

        var r=await http.GetAsync(url);
        if(r.IsSuccessStatusCode || scope=="api" && r.StatusCode==HttpStatusCode.NotFound)
        {
            failures.Remove(scope);
            return r;
        }
        using(r)
        {
            if(r.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            {
                var now=clock.GetUtcNow();
                var retry=r.Headers.RetryAfter;
                bool exhausted=r.Headers.TryGetValues("X-RateLimit-Remaining",out var remaining) && remaining.Contains("0");
                if(r.StatusCode==HttpStatusCode.Forbidden && !exhausted && retry==null &&
                    !((r.ReasonPhrase??"")+" "+await r.Content.ReadAsStringAsync()).Contains("rate limit",StringComparison.OrdinalIgnoreCase))
                    throw new HttpRequestException("GitHub 拒绝访问（403），请检查网络或发布页访问权限。");

                until=retry?.Date??now.Add(retry?.Delta??TimeSpan.Zero);
                if(exhausted && r.Headers.TryGetValues("X-RateLimit-Reset",out var values) &&
                    long.TryParse(values.FirstOrDefault(),out var reset) && reset is >0 and <253402300799)
                {
                    var next=DateTimeOffset.FromUnixTimeSeconds(reset).AddSeconds(1);
                    if(next>until)until=next;
                }
                int attempts=failures[scope]=Math.Min(7,failures.GetValueOrDefault(scope)+1);
                if(until<=now)until=now.AddMinutes(1<<(attempts-1));
                pauses[scope]=until;
                try { File.WriteAllText(path,until.ToUnixTimeSeconds().ToString()); }
                catch(Exception e) when(e is IOException or UnauthorizedAccessException) { }
                throw Limited(until);
            }
            throw new HttpRequestException($"GitHub 请求失败（{(int)r.StatusCode}），请稍后重试。");
        }
    }
}
