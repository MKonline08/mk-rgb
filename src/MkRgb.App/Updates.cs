using System.Net;
using System.Text.Json;

namespace MkRgb.App;

public sealed record Update(string Version, bool Newer, string Url);

/// <summary>Asks GitHub for the newest release. It sends nothing about you or your PC, and never downloads anything itself.</summary>
public static class Updates
{
    public static async Task<Update> Look(CancellationToken token)
    {
        using var web = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        web.DefaultRequestHeaders.UserAgent.ParseAdd("MK-RGB");
        using var reply = await web.GetAsync($"https://api.github.com/repos/{Program.Repository}/releases/latest", token);
        if (reply.StatusCode == HttpStatusCode.NotFound) throw new InvalidOperationException("No release has been published yet.");
        if (!reply.IsSuccessStatusCode) throw new InvalidOperationException("GitHub did not answer. Try again later.");
        return Read(await reply.Content.ReadAsStringAsync(token), Program.Version);
    }
    public static Update Read(string json, string current)
    {
        using var d = JsonDocument.Parse(json);
        var tag = d.RootElement.GetProperty("tag_name").GetString()!.TrimStart('v', 'V');
        var newer = Version.TryParse(tag.Split('-')[0], out var there) && Version.TryParse(current, out var here) && there > here;
        return new(tag, newer, $"https://github.com/{Program.Repository}/releases/latest");
    }
}
