using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DiscordServerSetup.Services;

/// <summary>
/// Llamadas de la API de Discord que Discord.Net no expone o hace mal: activar Comunidad, las plantillas de
/// servidor y crear foros (Discord.Net 3.20 no admite más de 5 etiquetas y descarta "etiqueta obligatoria").
/// </summary>
public class DiscordRawApi(HttpClient http)
{
    private const int MaxAttempts = 5;

    public static HttpClient CreateClient(string token, HttpMessageHandler? handler = null)
    {
        var client = handler == null ? new HttpClient() : new HttpClient(handler);
        client.BaseAddress = new Uri("https://discord.com/api/v10/");
        client.Timeout = TimeSpan.FromSeconds(30);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bot", token);
        client.DefaultRequestHeaders.UserAgent.ParseAdd("DiscordBot (https://discord.com, 4.0.0)");
        return client;
    }

    public async Task PatchGuildAsync(ulong guildId, JObject changes, CancellationToken ct = default) =>
        await SendAsync(HttpMethod.Patch, $"guilds/{guildId}", changes, ct);

    public async Task EnableCommunityAsync(ulong guildId, ulong rulesChannelId, ulong updatesChannelId, string locale,
        CancellationToken ct = default)
    {
        // "features" sustituye a la lista completa, así que hay que reenviar las que ya tiene.
        var guild = await SendAsync(HttpMethod.Get, $"guilds/{guildId}", null, ct);
        var features = guild["features"]?.ToObject<HashSet<string>>() ?? [];
        features.Add("COMMUNITY");
        await PatchGuildAsync(guildId, new JObject
        {
            ["features"] = JArray.FromObject(features),
            ["rules_channel_id"] = rulesChannelId.ToString(),
            ["public_updates_channel_id"] = updatesChannelId.ToString(),
            ["preferred_locale"] = locale
        }, ct);
    }

    public async Task<ulong> CreateChannelAsync(ulong guildId, JObject channel, CancellationToken ct = default) =>
        ulong.Parse((await SendAsync(HttpMethod.Post, $"guilds/{guildId}/channels", channel, ct))["id"]!.ToString());

    public async Task PatchChannelAsync(ulong channelId, JObject changes, CancellationToken ct = default) =>
        await SendAsync(HttpMethod.Patch, $"channels/{channelId}", changes, ct);

    /// <summary>
    /// Crea (o actualiza) la plantilla oficial del servidor y devuelve el enlace con el que
    /// cualquiera puede crear una copia suya con un clic.
    /// </summary>
    public async Task<string> PublishTemplateAsync(ulong guildId, string name, string description, CancellationToken ct = default)
    {
        var existing = (JArray)await SendAsync(HttpMethod.Get, $"guilds/{guildId}/templates", null, ct);
        var code = existing.FirstOrDefault()?["code"]?.ToString();
        if (code != null)
            await SendAsync(HttpMethod.Put, $"guilds/{guildId}/templates/{code}", null, ct);
        else
            code = (await SendAsync(HttpMethod.Post, $"guilds/{guildId}/templates",
                new JObject { ["name"] = name, ["description"] = description }, ct))["code"]!.ToString();
        return $"https://discord.new/{code}";
    }

    private async Task<JToken> SendAsync(HttpMethod method, string path, JObject? body, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            using var request = new HttpRequestMessage(method, path);
            if (body != null)
                request.Content = new StringContent(body.ToString(Formatting.None), Encoding.UTF8, "application/json");

            using var response = await http.SendAsync(request, ct);
            var text = await response.Content.ReadAsStringAsync(ct);
            if (response.IsSuccessStatusCode)
                return string.IsNullOrEmpty(text) ? new JObject() : JToken.Parse(text);

            var retryable = response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500;
            if (!retryable || attempt == MaxAttempts)
                throw new HttpRequestException($"Discord respondió {(int)response.StatusCode} a {method} {path}: {text}", null, response.StatusCode);

            var wait = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(attempt * 2);
            await Task.Delay(wait + TimeSpan.FromMilliseconds(250), ct);
        }
    }
}
