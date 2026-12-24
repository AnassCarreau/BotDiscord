using System.Text;
using Discord;
using Discord.Rest;
using Discord.WebSocket;
using DiscordServerSetup.Core;
using DiscordServerSetup.Models;
using DiscordServerSetup.Services;
using DiscordServerSetup.Storage;

namespace DiscordServerSetup.Features;

/// <summary>Tickets privados con transcripción al cerrarlos.</summary>
public class TicketsFeature(GuildRegistry registry, Database db) : IPanelFeature, IEventFeature
{
    private const int TranscriptLimit = 2000;

    public void Attach(DiscordSocketClient client) =>
        client.ChannelDestroyed += channel => Log.Background("tickets", () =>
        {
            // Si alguien borra el canal a mano, el usuario debe poder abrir otro ticket.
            if (db.GetTicketByChannel(channel.Id) is { IsOpen: true } ticket) db.CloseTicket(ticket.Id);
            return Task.CompletedTask;
        });

    public async Task<int> PublishAsync(RestGuild guild, ServerTemplate template, PanelPublisher panels)
    {
        if (template.Features.Tickets is not { } config) return 0;
        var components = new ComponentBuilder();
        foreach (var type in config.Types)
            components.WithButton(type.Label, $"ticket:open:{type.Id}", ButtonStyle.Primary, Text.ParseEmote(type.Emoji));
        await panels.PublishAsync(guild, "tickets", config.Channel, Embeds.Panel(template, config), components.Build());
        return 1;
    }

    /// <returns>Mensaje para el usuario.</returns>
    public async Task<string> OpenAsync(SocketGuildUser user, string typeId)
    {
        var guild = user.Guild;
        if (registry.Feature(guild.Id, f => f.Tickets) is not { } config ||
            config.Types.FirstOrDefault(t => t.Id == typeId) is not { } type)
            return "Este panel ya no está disponible.";

        var ticketId = db.OpenTicket(guild.Id, user.Id, type.Id);
        if (ticketId == null)
        {
            var open = db.GetOpenTicket(guild.Id, user.Id);
            if (open?.ChannelId is { } id && guild.GetTextChannel(id) != null) return $"Ya tienes un ticket abierto: <#{id}>";
            if (open is not { ChannelId: not null }) return "Ya se está abriendo tu ticket. Dame un segundo.";
            db.CloseTicket(open.Id);   // el canal se borró mientras el bot estaba apagado
            ticketId = db.OpenTicket(guild.Id, user.Id, type.Id);
            if (ticketId == null) return "Ya se está abriendo tu ticket. Dame un segundo.";
        }

        RestTextChannel channel;
        try
        {
            var staff = registry.Roles(guild, config.StaffRoles);
            channel = await guild.CreateTextChannelAsync($"🎫-{ticketId:0000}-{user.Username}", p =>
            {
                p.CategoryId = db.GetResource(guild.Id, "category", config.Category);
                p.Topic = $"{type.Label} · {user.Username} ({user.Id})";
                p.PermissionOverwrites = Overwrites(guild, user, staff);
            });
            db.SetTicketChannel(ticketId.Value, channel.Id);
        }
        catch
        {
            db.CloseTicket(ticketId.Value);
            throw;
        }

        var embed = new EmbedBuilder()
            .WithTitle($"{type.Emoji} {type.Label}".Trim())
            .WithDescription($"Hola, {user.Mention}. Cuéntanos con detalle qué necesitas y el equipo te responderá aquí.")
            .WithColor(Embeds.Neutral)
            .Build();
        await channel.SendMessageAsync(
            string.Join(' ', registry.Roles(guild, config.StaffRoles).Select(r => r.Mention).Prepend(user.Mention)),
            embed: embed,
            components: new ComponentBuilder().WithButton("Cerrar ticket", "ticket:close", ButtonStyle.Danger, new Emoji("🔒")).Build());
        return $"Tu ticket está listo: {channel.Mention}";
    }

    public bool CanClose(SocketGuildUser user, Ticket ticket) =>
        user.Id == ticket.UserId || user.GuildPermissions.ManageChannels ||
        registry.Feature(user.Guild.Id, f => f.Tickets) is { } config &&
        registry.Roles(user.Guild, config.StaffRoles).Any(user.Roles.Contains);

    /// <summary>Guarda la transcripción y borra el canal. Si la transcripción falla, el canal no se borra.</summary>
    public async Task CloseAsync(SocketTextChannel channel, Ticket ticket, SocketGuildUser closedBy)
    {
        if (!db.CloseTicket(ticket.Id)) return;
        try
        {
            var logs = registry.TextChannel(channel.Guild, registry.Feature(channel.Guild.Id, f => f.Logs)?.Channel);
            if (logs != null)
            {
                var messages = (await channel.GetMessagesAsync(TranscriptLimit).FlattenAsync()).Reverse().ToList();
                using var stream = new MemoryStream(Encoding.UTF8.GetBytes(Transcript(ticket, messages)));
                await logs.SendFileAsync(new FileAttachment(stream, $"ticket-{ticket.Id:0000}.txt"),
                    embed: Embeds.Simple($"🎫 Ticket **#{ticket.Id:0000}** de <@{ticket.UserId}> cerrado por {closedBy.Mention}. {messages.Count} mensajes."),
                    allowedMentions: AllowedMentions.None);
            }
        }
        catch
        {
            db.ReopenTicket(ticket.Id);
            throw;
        }
        await channel.DeleteAsync();
    }

    public static string Transcript(Ticket ticket, IEnumerable<IMessage> messages)
    {
        var sb = new StringBuilder($"Ticket #{ticket.Id:0000} · {ticket.Type} · usuario {ticket.UserId}\n\n");
        foreach (var m in messages)
        {
            sb.Append($"[{m.CreatedAt.UtcDateTime:yyyy-MM-dd HH:mm} UTC] {m.Author.Username} ({m.Author.Id}): {m.Content}\n");
            foreach (var e in m.Embeds.Where(e => e.Description != null)) sb.Append($"    [embed] {e.Title} {e.Description}\n");
            foreach (var a in m.Attachments) sb.Append($"    [archivo] {a.Filename} {a.Url}\n");
        }
        return sb.ToString();
    }

    private static List<Overwrite> Overwrites(SocketGuild guild, SocketGuildUser user, IEnumerable<SocketRole> staff)
    {
        const ulong member = (ulong)(ChannelPermission.ViewChannel | ChannelPermission.SendMessages | ChannelPermission.ReadMessageHistory |
                                     ChannelPermission.AttachFiles | ChannelPermission.EmbedLinks | ChannelPermission.AddReactions);
        const ulong team = member | (ulong)ChannelPermission.ManageMessages;
        var result = new List<Overwrite>
        {
            new(guild.EveryoneRole.Id, PermissionTarget.Role, new OverwritePermissions(0, (ulong)ChannelPermission.ViewChannel)),
            new(user.Id, PermissionTarget.User, new OverwritePermissions(member, 0)),
            new(guild.CurrentUser.Id, PermissionTarget.User, new OverwritePermissions(team | (ulong)ChannelPermission.ManageChannels, 0))
        };
        result.AddRange(staff.Select(r => new Overwrite(r.Id, PermissionTarget.Role, new OverwritePermissions(team, 0))));
        return result;
    }
}
