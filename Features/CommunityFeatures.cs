using System.Collections.Concurrent;
using Discord;
using Discord.WebSocket;
using DiscordServerSetup.Core;
using DiscordServerSetup.Services;
using DiscordServerSetup.Storage;

namespace DiscordServerSetup.Features;

/// <summary>Felicita a cada miembro en su día y le presta el rol de cumpleaños hasta medianoche.</summary>
public class BirthdaysFeature(GuildRegistry registry, Database db, DiscordSocketClient client) : IScheduledFeature
{
    private const int AnnounceHour = 9;

    public TimeSpan Interval => TimeSpan.FromMinutes(5);

    public Task TickAsync(CancellationToken ct) => client.ForEachGuildAsync(guild => TickAsync(guild, ct), ct);

    private async Task TickAsync(SocketGuild guild, CancellationToken ct)
    {
        if (registry.Template(guild.Id) is not { Features.Birthdays: { } config } template) return;
        var now = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, template.Zone);
        var today = db.GetBirthdays(guild.Id).Where(b => IsToday(b.Day, b.Month, now.Date))
            .Select(b => guild.GetUser(b.UserId)).OfType<SocketGuildUser>().ToList();

        if (registry.Role(guild, config.Role) is { } role)
        {
            foreach (var user in role.Members.Except(today).ToList()) await user.RemoveRoleAsync(role);
            foreach (var user in today.Where(u => !u.Roles.Contains(role))) await user.AddRoleAsync(role);
        }

        if (now.Hour < AnnounceHour || registry.TextChannel(guild, config.Channel) is not { } channel) return;
        foreach (var user in today)
            await Feed.PublishOnceAsync(db, guild.Id, "birthday", $"{now:yyyy-MM-dd}:{user.Id}", () =>
                channel.SendMessageAsync(
                    Text.Fill(config.Message, ("usuario", user.Mention), ("nombre", Format.Sanitize(user.DisplayName)), ("servidor", guild.Name)),
                    allowedMentions: new AllowedMentions { UserIds = [user.Id] }));
    }

    /// <summary>Quien nació un 29 de febrero lo celebra el 28 los años que no son bisiestos.</summary>
    public static bool IsToday(int day, int month, DateTime date) =>
        (day, month) == (date.Day, date.Month) ||
        (day, month) == (29, 2) && (date.Day, date.Month) == (28, 2) && !DateTime.IsLeapYear(date.Year);
}

/// <summary>Añade 👍 y 👎 a cada sugerencia nueva del foro.</summary>
public class SuggestionsFeature(GuildRegistry registry, Database db) : IEventFeature
{
    public void Attach(DiscordSocketClient client) =>
        client.ThreadCreated += thread => Log.Background("sugerencias", () => CreatedAsync(thread));

    private async Task CreatedAsync(SocketThreadChannel thread)
    {
        if (registry.Feature(thread.Guild.Id, f => f.Suggestions) is not { } config) return;
        if (registry.Channel<SocketForumChannel>(thread.Guild, config.ForumChannel) is not { } forum || thread.ParentChannel.Id != forum.Id) return;
        // El evento se repite cuando el bot entra en un hilo antiguo.
        if (!db.TryPublish(thread.Guild.Id, "suggestion", thread.Id.ToString())) return;
        // En los foros, el primer mensaje comparte ID con el hilo.
        if (await thread.GetMessageAsync(thread.Id) is IUserMessage message)
            await message.AddReactionsAsync([new Emoji("👍"), new Emoji("👎")]);
    }
}

/// <summary>Contador de miembros en el nombre de un canal de voz.</summary>
public class MemberCounterFeature(GuildRegistry registry, DiscordSocketClient client) : IScheduledFeature
{
    /// <summary>Discord solo permite renombrar un canal dos veces cada diez minutos.</summary>
    public TimeSpan Interval => TimeSpan.FromMinutes(10);

    public Task TickAsync(CancellationToken ct) => client.ForEachGuildAsync(guild => TickAsync(guild, ct), ct);

    private async Task TickAsync(SocketGuild guild, CancellationToken ct)
    {
        if (registry.Feature(guild.Id, f => f.MemberCounter) is not { } config) return;
        if (registry.Channel<SocketVoiceChannel>(guild, config.Channel) is not { } channel) return;
        var name = Text.Fill(config.Format, ("miembros", Text.Number(guild.MemberCount)));
        if (channel.Name != name) await channel.ModifyAsync(c => c.Name = name);
    }
}

/// <summary>Detecta entradas masivas, pausa las invitaciones y avisa al equipo.</summary>
public class AntiRaidFeature(GuildRegistry registry) : IEventFeature
{
    private readonly ConcurrentDictionary<ulong, Queue<DateTimeOffset>> _joins = new();

    public void Attach(DiscordSocketClient client) =>
        client.UserJoined += user => Log.Background("antiraid", () => JoinedAsync(user));

    private async Task JoinedAsync(SocketGuildUser user)
    {
        var guild = user.Guild;
        if (registry.Template(guild.Id) is not { Features.AntiRaid: { } config } template) return;
        if (!IsRaid(guild.Id, config.Joins, TimeSpan.FromSeconds(config.Seconds), DateTimeOffset.UtcNow)) return;

        var until = DateTimeOffset.UtcNow.AddMinutes(config.PauseInvitesMinutes);
        await guild.ModifyIncidentActionsAsync(p => p.InvitesDisabledUntil = until);
        var channel = registry.TextChannel(guild, template.Features.Logs?.Channel ?? template.Server.UpdatesChannel);
        if (channel != null)
            await channel.SendMessageAsync(embed: Embeds.Simple(
                $"🚨 **Posible raid:** {config.Joins} entradas en {config.Seconds} segundos. " +
                $"He pausado las invitaciones; se reactivan {TimestampTag.FormatFromDateTimeOffset(until, TimestampTagStyles.Relative)}.", Embeds.Bad));
    }

    /// <summary>Ventana deslizante. Al saltar se vacía, para avisar una vez por oleada y no por cada entrada.</summary>
    public bool IsRaid(ulong guildId, int joins, TimeSpan window, DateTimeOffset now)
    {
        var queue = _joins.GetOrAdd(guildId, _ => new Queue<DateTimeOffset>());
        lock (queue)
        {
            queue.Enqueue(now);
            while (queue.Count > 0 && now - queue.Peek() > window) queue.Dequeue();
            if (queue.Count < joins) return false;
            queue.Clear();
            return true;
        }
    }
}
