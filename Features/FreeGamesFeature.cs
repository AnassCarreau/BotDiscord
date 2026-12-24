using Discord;
using Discord.WebSocket;
using DiscordServerSetup.Services;
using DiscordServerSetup.Storage;
using DiscordServerSetup.Core;
using Newtonsoft.Json.Linq;

namespace DiscordServerSetup.Features;

public record FreeGame(string Id, string Title, string Description, string Url, string? ImageUrl, DateTimeOffset EndsAt);

/// <summary>Avisa de los juegos que Epic Games regala.</summary>
public class FreeGamesFeature(GuildRegistry registry, Database db, DiscordSocketClient client, FeedClient feeds) : IScheduledFeature
{
    private const string Source = "https://store-site-backend-static.ak.epicgames.com/freeGamesPromotions?locale=es-ES&country=ES&allowCountries=ES";

    public TimeSpan Interval => TimeSpan.FromHours(1);

    public async Task TickAsync(CancellationToken ct)
    {
        var targets = client.Guilds
            .Select(g => (Guild: g, Config: registry.Feature(g.Id, f => f.FreeGames)))
            .Where(t => t.Config != null).ToList();
        if (targets.Count == 0) return;

        var games = Parse(await feeds.GetAsync(Source, ct), DateTimeOffset.UtcNow);
        foreach (var (guild, config) in targets)
        {
            if (registry.TextChannel(guild, config!.Channel) is not { } channel) continue;
            var ping = registry.Role(guild, config.PingRole);
            foreach (var game in games)
                await Feed.PublishOnceAsync(db, guild.Id, "freegame", $"{game.Id}:{game.EndsAt:yyyy-MM-dd}", () =>
                    channel.SendMessageAsync(ping?.Mention, embed: Build(game),
                        components: new ComponentBuilder().WithButton("Conseguirlo", style: ButtonStyle.Link, url: game.Url).Build(),
                        allowedMentions: ping == null ? AllowedMentions.None : new AllowedMentions { RoleIds = [ping.Id] }));
        }
    }

    /// <summary>Extrae los juegos con un descuento del 100 % activo ahora mismo.</summary>
    public static List<FreeGame> Parse(JObject response, DateTimeOffset now)
    {
        var games = new List<FreeGame>();
        foreach (var item in response.SelectToken("data.Catalog.searchStore.elements") as JArray ?? [])
        {
            var offer = item.SelectTokens("promotions.promotionalOffers[*].promotionalOffers[*]").FirstOrDefault(o =>
                (int?)o.SelectToken("discountSetting.discountPercentage") == 0 &&   // porcentaje que se paga
                Date(o["startDate"]) <= now && Date(o["endDate"]) > now);
            if (offer == null) continue;

            var slug = new[]
                {
                    (string?)item.SelectToken("catalogNs.mappings[0].pageSlug"),
                    (string?)item.SelectToken("offerMappings[0].pageSlug"),
                    (string?)item["productSlug"]
                }
                .FirstOrDefault(s => !string.IsNullOrEmpty(s) && s != "[]")?.Split('/')[0];
            var images = item["keyImages"] as JArray ?? [];
            var image = images.FirstOrDefault(i => (string?)i["type"] == "OfferImageWide") ?? images.FirstOrDefault();

            games.Add(new FreeGame(
                (string?)item["id"] ?? (string?)item["title"] ?? "",
                (string?)item["title"] ?? "Juego gratis",
                (string?)item["description"] ?? "",
                slug == null ? "https://store.epicgames.com/es-ES/free-games" : $"https://store.epicgames.com/es-ES/p/{Uri.EscapeDataString(slug)}",
                (string?)image?["url"],
                Date(offer["endDate"])));
        }
        return games;
    }

    private static DateTimeOffset Date(JToken? token) => token switch
    {
        { Type: JTokenType.Date } => new DateTimeOffset(DateTime.SpecifyKind(token.Value<DateTime>().ToUniversalTime(), DateTimeKind.Utc)),
        { Type: JTokenType.String } when DateTimeOffset.TryParse((string?)token, out var date) => date,
        _ => DateTimeOffset.MinValue
    };

    private static Embed Build(FreeGame game)
    {
        var embed = new EmbedBuilder()
            .WithTitle($"🎮 {Text.Truncate(game.Title, 200)}")
            .WithDescription($"{Text.Truncate(game.Description, 1000)}\n\n**Gratis en Epic Games** hasta {TimestampTag.FormatFromDateTimeOffset(game.EndsAt, TimestampTagStyles.LongDate)}.")
            .WithColor(Embeds.Good);
        if (Uri.TryCreate(game.ImageUrl, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps)
            embed.WithImageUrl(url.AbsoluteUri);
        return embed.Build();
    }
}
