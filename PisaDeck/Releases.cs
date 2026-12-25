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
    static readonly HttpClient http = new() { Timeout=TimeSpan.FromSeconds(25) };
    static Release() { http.DefaultRequestHeaders.UserAgent.ParseAdd("PisaDeck/"+Current[1..]); }

    public bool Newer => !Draft && !Prerelease && Version.TryParse(Tag.TrimStart('v'),out var version)
        && version>Version.Parse(Current[1..]);
    public bool Notify(Settings options)=>Newer && options.Skip!=Tag;
    public IEnumerable<Asset> Plugins => Assets.Where(x=>x.Name.StartsWith("PisaDeck.Plugin.")&&x.Name.EndsWith(".zip"));

    public static Task<Release?> Latest() => LatestFrom("PisaDeck");
    public static Task<Release?> Catalog() => LatestFrom("PisaDeck-Plugins");

    static async Task<Release?> LatestFrom(string repository)
    {
        using var r=await http.GetAsync($"https://api.github.com/repos/CCryptog/{repository}/releases/latest");
        if(r.StatusCode==HttpStatusCode.NotFound) return null;
        r.EnsureSuccessStatusCode();
        return await r.Content.ReadFromJsonAsync<Release>();
    }

    public static bool IsCatalogAsset(Asset asset) =>
        asset.Name.StartsWith("PisaDeck.Plugin.",StringComparison.Ordinal) && asset.Name.EndsWith(".zip",StringComparison.Ordinal)
        && asset.Url.StartsWith(PluginRepo+"/releases/download/",StringComparison.Ordinal)
        && asset.Digest != null && asset.Size is > 0 and <= 16*1024*1024;

    public static async Task Download(Asset asset)
    {
        if(!IsCatalogAsset(asset)) throw new InvalidDataException("发布附件来源、大小或摘要无效");
        var data=await http.GetByteArrayAsync(asset.Url);
        Extension.Install(data,asset.Digest!);
    }
}
