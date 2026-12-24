using Discord;
using Discord.WebSocket;
using DiscordServerSetup.Core;
using DiscordServerSetup.Services;
using DiscordServerSetup.Storage;

namespace DiscordServerSetup.Features;

/// <summary>Sorteos con botón que se resuelven solos, aunque el bot se reinicie entre medias.</summary>
public class GiveawaysFeature(GuildRegistry registry, Database db, DiscordSocketClient client) : IScheduledFeature
{
    public TimeSpan Interval => TimeSpan.FromSeconds(15);

    public async Task<string> CreateAsync(SocketGuildUser host, string prize, TimeSpan duration, int winners)
    {
        if (registry.Feature(host.Guild.Id, f => f.Giveaways) is not { } config ||
            registry.TextChannel(host.Guild, config.Channel) is not { } channel)
            return "Los sorteos no están activos en este servidor.";

        var endsAt = Database.Now + (long)duration.TotalSeconds;
        var id = db.AddGiveaway(host.Guild.Id, channel.Id, host.Id, prize, winners, endsAt);
        try
        {
            var ping = registry.Role(host.Guild, config.PingRole);
            var message = await channel.SendMessageAsync(ping?.Mention,
                embed: Announcement(db.GetGiveaway(host.Guild.Id, id)!, 0),
                components: JoinButton(id),
                allowedMentions: ping == null ? AllowedMentions.None : new AllowedMentions { RoleIds = [ping.Id] });
            db.SetGiveawayMessage(id, message.Id);
        }
        catch
        {
            db.DeleteGiveaway(id);
            throw;
        }
        return $"🎉 Sorteo n.º {id} publicado en {channel.Mention}.";
    }

    public async Task TickAsync(CancellationToken ct)
    {
        foreach (var giveaway in db.GetDueGiveaways())
        {
            try { await FinishAsync(giveaway); }
            catch (Exception ex) { Log.Error($"No se pudo cerrar el sorteo {giveaway.Id}", ex); }
        }
    }

    public async Task<bool> FinishAsync(Giveaway giveaway)
    {
        var guild = client.GetGuild(giveaway.GuildId);
        if (guild is not { IsConnected: true }) return false;   // se reintentará cuando el servidor esté disponible
        await EnsureMembersAsync(guild);
        if (!db.CloseGiveaway(giveaway.Id)) return false;

        var channel = guild.GetTextChannel(giveaway.ChannelId);
        if (channel == null) return true;

        var winners = PickWinners(guild, giveaway);
        if (giveaway.MessageId is { } messageId && await channel.GetMessageAsync(messageId) is IUserMessage message)
            await message.ModifyAsync(m =>
            {
                m.Embed = Announcement(giveaway, db.GetEntries(giveaway.Id).Count, winners);
                m.Components = new ComponentBuilder().Build();
            });
        await AnnounceAsync(channel, giveaway, winners);
        return true;
    }

    public async Task<string> RerollAsync(SocketGuild guild, long id)
    {
        if (db.GetGiveaway(guild.Id, id) is not { } giveaway) return "No existe ese sorteo.";
        if (giveaway.IsOpen) return "Ese sorteo todavía no ha terminado.";
        if (guild.GetTextChannel(giveaway.ChannelId) is not { } channel) return "El canal del sorteo ya no existe.";
        await EnsureMembersAsync(guild);
        await AnnounceAsync(channel, giveaway, PickWinners(guild, giveaway));
        return "🎲 Nuevos ganadores elegidos.";
    }

    /// <summary>Recién arrancado, el bot aún no conoce a todos los miembros y descartaría a los participantes.</summary>
    private static async Task EnsureMembersAsync(SocketGuild guild)
    {
        if (!guild.HasAllMembers) await guild.DownloadUsersAsync().WaitAsync(TimeSpan.FromSeconds(60));
    }

    private List<ulong> PickWinners(SocketGuild guild, Giveaway giveaway) =>
        Casino.Draw(db.GetEntries(giveaway.Id).Where(id => guild.GetUser(id) != null), giveaway.Winners);

    private static Task AnnounceAsync(SocketTextChannel channel, Giveaway giveaway, List<ulong> winners) =>
        channel.SendMessageAsync(
            winners.Count == 0
                ? $"El sorteo de **{Format.Sanitize(giveaway.Prize)}** ha terminado sin participantes válidos."
                : $"🎉 ¡Enhorabuena, {string.Join(", ", winners.Select(MentionUtils.MentionUser))}! " +
                  $"{(winners.Count == 1 ? "Ganas" : "Ganáis")} **{Format.Sanitize(giveaway.Prize)}**.",
            allowedMentions: new AllowedMentions { UserIds = winners });

    public static Embed Announcement(Giveaway g, int entries, List<ulong>? winners = null)
    {
        var end = DateTimeOffset.FromUnixTimeSeconds(g.EndsAt);
        var embed = new EmbedBuilder()
            .WithTitle($"🎁 {Text.Truncate(g.Prize, 200)}")
            .WithColor(winners == null ? Embeds.Good : Embeds.Neutral)
            .AddField("Organiza", MentionUtils.MentionUser(g.HostId), true)
            .AddField("Ganadores", winners is { Count: > 0 }
                ? string.Join(", ", winners.Select(MentionUtils.MentionUser))
                : winners != null ? "Nadie" : g.Winners.ToString(), true)
            .AddField("Participantes", entries, true)
            .WithFooter($"Sorteo n.º {g.Id}");
        embed.WithDescription(winners == null
            ? $"Pulsa el botón para participar.\nTermina {TimestampTag.FormatFromDateTimeOffset(end, TimestampTagStyles.Relative)}."
            : "Sorteo terminado.");
        return embed.Build();
    }

    private static MessageComponent JoinButton(long id) =>
        new ComponentBuilder().WithButton("Participar", $"giveaway:{id}", ButtonStyle.Success, new Emoji("🎉")).Build();
}
