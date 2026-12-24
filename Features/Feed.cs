using DiscordServerSetup.Core;
using DiscordServerSetup.Storage;
using Newtonsoft.Json.Linq;

namespace DiscordServerSetup.Features;

/// <summary>Ayudas para publicaciones automáticas.</summary>
public static class Feed
{
    /// <summary>Publica una sola vez por clave. Si el envío falla, queda pendiente para el próximo intento.</summary>
    public static async Task PublishOnceAsync(Database db, ulong guildId, string feed, string key, Func<Task> send)
    {
        if (!db.TryPublish(guildId, feed, key)) return;
        try { await send(); }
        catch
        {
            db.Unpublish(guildId, feed, key);
            throw;
        }
    }
}

/// <summary>Cliente para las API públicas de contenidos. No lleva el token de Discord.</summary>
public class FeedClient(HttpClient http)
{
    public async Task<JObject> GetAsync(string url, CancellationToken ct)
    {
        using var response = await http.GetAsync(url, ct);
        response.EnsureSuccessStatusCode();
        return JObject.Parse(await response.Content.ReadAsStringAsync(ct));
    }
}
