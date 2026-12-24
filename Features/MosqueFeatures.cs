using System.Globalization;
using Discord;
using Discord.WebSocket;
using DiscordServerSetup.Core;
using DiscordServerSetup.Models;
using DiscordServerSetup.Services;
using DiscordServerSetup.Storage;
using Newtonsoft.Json.Linq;

namespace DiscordServerSetup.Features;

public record PrayerDay(string TimeZone, IReadOnlyDictionary<string, TimeOnly> Times);

/// <summary>Tabla diaria de horarios de rezo y aviso en cada uno (api.aladhan.com).</summary>
public class PrayerTimesFeature(GuildRegistry registry, Database db, DiscordSocketClient client, FeedClient feeds) : IScheduledFeature
{
    private static readonly (string Key, string Label)[] Prayers =
        [("Fajr", "🌅 Fajr"), ("Dhuhr", "☀️ Dhuhr"), ("Asr", "🌤️ Asr"), ("Maghrib", "🌇 Maghrib"), ("Isha", "🌙 Isha")];

    private static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(10);
    private readonly Dictionary<string, (PrayerDay? Day, DateTimeOffset RetryAt)> _cache = new();

    public TimeSpan Interval => TimeSpan.FromMinutes(1);

    public Task TickAsync(CancellationToken ct) => client.ForEachGuildAsync(guild => TickAsync(guild, ct), ct);

    private async Task TickAsync(SocketGuild guild, CancellationToken ct)
    {
        if (registry.Template(guild.Id) is not { Features.PrayerTimes: { } config } template) return;
        if (registry.TextChannel(guild, config.Channel) is not { } channel) return;

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, template.Zone).DateTime);
        var days = new List<(PrayerCity City, PrayerDay Day)>();
        foreach (var city in config.Cities)
            if (await GetDayAsync(city, config.Method, today, ct) is { } day) days.Add((city, day));

        if (days.Count == config.Cities.Count)
            await Feed.PublishOnceAsync(db, guild.Id, "prayer-table", $"{today:yyyy-MM-dd}", () =>
                channel.SendMessageAsync(embed: Table(template, today, days)));

        foreach (var (city, day) in days.Where(d => d.City.Notify))
            foreach (var (key, label) in Prayers)
                if (IsDue(day, key, today, DateTimeOffset.UtcNow))
                    await Feed.PublishOnceAsync(db, guild.Id, "prayer", $"{today:yyyy-MM-dd}:{city.City}:{key}", () =>
                        channel.SendMessageAsync(embed: Embeds.Simple($"🕌 Hora de **{label}** en **{city.City}** ({day.Times[key]:HH\\:mm}).", Embeds.ColorOf(template))));
    }

    /// <summary>Se avisa en los cinco minutos siguientes a la hora, por si el bot estaba ocupado o arrancando.</summary>
    public static bool IsDue(PrayerDay day, string prayer, DateOnly date, DateTimeOffset now)
    {
        if (!day.Times.TryGetValue(prayer, out var time) || !TimeZoneInfo.TryFindSystemTimeZoneById(day.TimeZone, out var zone)) return false;
        var elapsed = TimeZoneInfo.ConvertTime(now, zone).DateTime - date.ToDateTime(time);
        return elapsed >= TimeSpan.Zero && elapsed < TimeSpan.FromMinutes(5);
    }

    public static PrayerDay Parse(JObject response)
    {
        var times = new Dictionary<string, TimeOnly>();
        foreach (var (key, _) in Prayers)
        {
            // Llega como "05:12" o "05:12 (CEST)".
            var value = ((string?)response.SelectToken($"data.timings.{key}"))?.Split(' ')[0];
            if (TimeOnly.TryParseExact(value, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) times[key] = time;
        }
        if (times.Count != Prayers.Length) throw new FormatException("La API de horarios de rezo ha respondido con un formato inesperado.");
        return new PrayerDay((string?)response.SelectToken("data.meta.timezone") ?? "UTC", times);
    }

    private async Task<PrayerDay?> GetDayAsync(PrayerCity city, int? method, DateOnly date, CancellationToken ct)
    {
        var key = $"{date:yyyy-MM-dd}:{city.City}:{city.Country}:{method}";
        if (_cache.TryGetValue(key, out var cached) && (cached.Day != null || cached.RetryAt > DateTimeOffset.UtcNow)) return cached.Day;
        foreach (var old in _cache.Keys.Where(k => string.CompareOrdinal(k, $"{date.AddDays(-1):yyyy-MM-dd}") < 0).ToList()) _cache.Remove(old);

        try
        {
            var url = $"https://api.aladhan.com/v1/timingsByCity/{date:dd-MM-yyyy}?city={Uri.EscapeDataString(city.City)}&country={Uri.EscapeDataString(city.Country)}" +
                      (method is { } m ? $"&method={m}" : "");
            var day = Parse(await feeds.GetAsync(url, ct));
            _cache[key] = (day, default);
            return day;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            Log.Warn($"Horarios de rezo de {city.City}: {ex.Message}. Reintento en {RetryDelay.TotalMinutes} minutos.");
            _cache[key] = (null, DateTimeOffset.UtcNow + RetryDelay);
            return null;
        }
    }

    private static Embed Table(ServerTemplate template, DateOnly date, List<(PrayerCity City, PrayerDay Day)> days)
    {
        var embed = new EmbedBuilder().WithTitle($"🕌 Horarios de rezo · {date:dd/MM/yyyy}").WithColor(Embeds.ColorOf(template));
        foreach (var (city, day) in days)
            embed.AddField($"📍 {city.City}", string.Join('\n', Prayers.Select(p => $"{p.Label} `{day.Times[p.Key]:HH\\:mm}`")), true);
        return embed.Build();
    }
}

/// <summary>Un versículo al día (api.alquran.cloud).</summary>
public class DailyVerseFeature(GuildRegistry registry, Database db, DiscordSocketClient client, FeedClient feeds) : IScheduledFeature
{
    private const int VerseCount = 6236;

    public TimeSpan Interval => TimeSpan.FromMinutes(10);

    public Task TickAsync(CancellationToken ct) => client.ForEachGuildAsync(guild => TickAsync(guild, ct), ct);

    private async Task TickAsync(SocketGuild guild, CancellationToken ct)
    {
        if (registry.Template(guild.Id) is not { Features.DailyVerse: { } config } template) return;
        if (registry.TextChannel(guild, config.Channel) is not { } channel) return;
        var now = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, template.Zone);
        if (now.Hour < config.Hour) return;

        await Feed.PublishOnceAsync(db, guild.Id, "verse", $"{now:yyyy-MM-dd}", async () =>
        {
            var url = $"https://api.alquran.cloud/v1/ayah/{Casino.Between(1, VerseCount)}/editions/quran-uthmani,{Uri.EscapeDataString(config.Edition)}";
            await channel.SendMessageAsync(embed: Build(template, await feeds.GetAsync(url, ct)));
        });
    }

    public static Embed Build(ServerTemplate template, JObject response)
    {
        if (response["data"] is not JArray { Count: 2 } editions) throw new FormatException("La API de versículos ha respondido con un formato inesperado.");
        return new EmbedBuilder()
            .WithTitle("📖 Versículo del día")
            .WithDescription($"{Text.Truncate((string?)editions[0]["text"], 1800)}\n\n*{Text.Truncate((string?)editions[1]["text"], 1800)}*")
            .WithFooter($"Sura {editions[0].SelectToken("surah.englishName")} ({editions[0].SelectToken("surah.number")}:{editions[0]["numberInSurah"]})")
            .WithColor(Embeds.ColorOf(template))
            .Build();
    }
}
