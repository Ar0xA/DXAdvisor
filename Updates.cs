using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DXAdvisor;

static class Updates
{
    public static readonly string Installed = typeof(Updates).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
    static readonly HttpClient Http = CreateHttp(new HttpClientHandler());
    static readonly HttpClient Backup = CreateHttp(DnsFallback.Shared.CreateHandler());
    static HttpClient CreateHttp(HttpMessageHandler handler) => new(handler)
    {
        Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 4_000_000,
        DefaultRequestHeaders = { { "User-Agent","DXAdvisor/"+Installed } }
    };

    public static Uri ReleasePage(string tag) =>
        new("https://github.com/Ar0xA/DXAdvisor/releases/tag/"+Uri.EscapeDataString(tag));

    // Compare tags such as 0.2b numerically, with a final release above its beta.
    static Version? Parse(string tag)
    {
        var match = Regex.Match(tag,@"\A[vV]?(\d+\.\d+(?:\.\d+)?)(b|-beta)?\z",RegexOptions.IgnoreCase);
        if (!match.Success || !Version.TryParse(match.Groups[1].Value,out var number)) return null;
        return new(number.Major,number.Minor,Math.Max(0,number.Build),match.Groups[2].Success ? 0 : 1);
    }

    public static string? FindUpdate(string json, string installed, string? skipped)
    {
        var latest = Parse(installed);
        if (latest == null) return null;
        string? result = null;
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array) return null;
        foreach (var release in document.RootElement.EnumerateArray())
        {
            if (release.ValueKind != JsonValueKind.Object ||
                !release.TryGetProperty("draft",out var draft) || draft.ValueKind != JsonValueKind.False ||
                !release.TryGetProperty("tag_name",out var name) || name.ValueKind != JsonValueKind.String) continue;
            var tag = name.GetString()!;
            if (Parse(tag) is not {} version || version <= latest) continue;
            latest = version;
            result = tag;
        }
        return result == skipped ? null : result;
    }

    public static async Task<string?> Check(string? skipped,bool publicDns)
    {
        try
        {
            // GitHub's /latest excludes the project's beta releases.
            var json = await (publicDns ? Backup : Http).GetStringAsync("https://api.github.com/repos/Ar0xA/DXAdvisor/releases").ConfigureAwait(false);
            return FindUpdate(json,Installed,skipped);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or IOException)
        {
            return null;
        }
    }
}
