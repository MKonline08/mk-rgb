using System.Net;
using System.Text.Json;

namespace MkRgb.App;

public sealed record Update(string Version, bool Newer, string Url);

/// <summary>Asks GitHub for the newest release. It sends nothing about you or your PC, and never downloads anything itself.</summary>
public static class Updates
{
    public static async Task<Update> Look(CancellationToken token)
    {
        using var web = new HttpClient { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 4 << 20 };
        web.DefaultRequestHeaders.UserAgent.ParseAdd("MK-RGB");
        try
        {
            using var reply = await web.GetAsync($"https://api.github.com/repos/{Program.Repository}/releases/latest", token);
            if (reply.StatusCode == HttpStatusCode.NotFound) throw new InvalidOperationException("No release has been published yet.");
            if (!reply.IsSuccessStatusCode) throw new InvalidOperationException("GitHub did not answer. Try again later.");
            return Read(await reply.Content.ReadAsStringAsync(token), Program.Version);
        }
        // Taking too long looks like being canceled.
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException && !token.IsCancellationRequested) { throw new InvalidOperationException("MK RGB could not reach GitHub. Check your internet connection."); }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or NullReferenceException) { throw new InvalidOperationException("GitHub gave an answer MK RGB doesn't understand. Try again later."); }
    }
    public static Update Read(string json, string current)
    {
        using var d = JsonDocument.Parse(json);
        var tag = d.RootElement.GetProperty("tag_name").GetString()!.TrimStart('v', 'V');
        var newer = Version.TryParse(tag.Split('-')[0], out var there) && Version.TryParse(current, out var here) && there > here;
        return new(tag, newer, $"https://github.com/{Program.Repository}/releases/latest");
    }
}
