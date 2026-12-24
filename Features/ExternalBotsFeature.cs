using System.Collections.Concurrent;
using Discord;
using Discord.Rest;
using Discord.WebSocket;
using DiscordServerSetup.Core;
using DiscordServerSetup.Models;
using DiscordServerSetup.Services;
using DiscordServerSetup.Storage;

namespace DiscordServerSetup.Features;

/// <summary>
/// Instalador de bots externos. Discord obliga a que una persona autorice cada bot, así que el panel deja un
/// botón con el enlace ya preparado; en cuanto el bot entra, se le dan rol, posición y canales sin tocar nada.
/// </summary>
public class ExternalBotsFeature(
    GuildRegistry registry, TemplateStore templates, Database db, DiscordRestClient rest,
    PanelPublisher panels, RoleOrganizer organizer, LogsFeature logs) : IPanelFeature, IEventFeature
{
    private const string Kind = "external-bot";

    private const ulong TextAccess = (ulong)(ChannelPermission.ViewChannel | ChannelPermission.SendMessages | ChannelPermission.EmbedLinks |
        ChannelPermission.AttachFiles | ChannelPermission.ReadMessageHistory | ChannelPermission.AddReactions | ChannelPermission.UseExternalEmojis);
    private const ulong VoiceAccess = (ulong)(ChannelPermission.ViewChannel | ChannelPermission.Connect | ChannelPermission.Speak);

    private readonly ConcurrentDictionary<ulong, bool> _verified = new();

    public void Attach(DiscordSocketClient client)
    {
        client.UserJoined += user => user.IsBot ? Log.Background("instalador de bots", () => JoinedAsync(user)) : Task.CompletedTask;
        client.UserLeft += (guild, user) => user.IsBot ? Log.Background("instalador de bots", () => LeftAsync(guild, user)) : Task.CompletedTask;
    }

    public async Task<int> PublishAsync(RestGuild guild, ServerTemplate template, PanelPublisher publisher)
    {
        if (template.Bots.Count == 0) return 0;

        var lines = new List<string>();
        var components = new ComponentBuilder();
        var buttons = 0;
        foreach (var (id, bot) in template.Bots.Select(b => (b.Id, templates.Bots[b.Id])))
        {
            var installed = await guild.GetUserAsync(bot.ClientId) != null;
            var trusted = installed || await VerifyAsync(bot);
            lines.Add($"{(installed ? "✅" : trusted ? "⬜" : "⚠️")} **{bot.Name}** — {bot.Purpose}" +
                      (trusted ? "" : " *(no he podido comprobar su identidad: búscalo en su web oficial)*"));
            if (installed || !trusted) continue;
            components.WithButton(bot.Name, style: ButtonStyle.Link, url: bot.InviteUrl(guild.Id), row: buttons++ / 5);
        }

        var embed = new EmbedBuilder()
            .WithTitle("🤖 Bots externos recomendados")
            .WithDescription("Son opcionales: el servidor ya funciona completo sin ellos. Pulsa un botón y autorízalo; " +
                             "el rol, los permisos y los canales se los doy yo en cuanto entre.\n\n" + string.Join('\n', lines))
            .WithColor(Embeds.ColorOf(template))
            .Build();
        await publisher.PublishAsync(guild, "bots", template.BotsChannel!, embed, buttons > 0 ? components.Build() : null);
        return 1;
    }

    /// <summary>Comprueba en Discord que el ID corresponde al bot esperado y que está verificado.</summary>
    private async Task<bool> VerifyAsync(CatalogBot bot)
    {
        if (_verified.TryGetValue(bot.ClientId, out var known)) return known;
        try
        {
            var user = await rest.GetUserAsync(bot.ClientId);
            var ok = user is { IsBot: true } && bot.MatchesUsername(user.Username) &&
                     user.PublicFlags?.HasFlag(UserProperties.VerifiedBot) == true;
            if (!ok) Log.Warn($"El ID {bot.ClientId} no corresponde a {bot.Name}: es '{user?.Username ?? "desconocido"}'. No se enlazará.");
            return _verified[bot.ClientId] = ok;
        }
        catch (Exception ex)
        {
            Log.Warn($"No se pudo comprobar {bot.Name}: {ex.Message}");
            return false;   // sin guardar, para volver a intentarlo
        }
    }

    /// <summary>Configura los bots que entraron mientras este estaba apagado.</summary>
    public async Task CatchUpAsync(SocketGuild guild)
    {
        if (registry.Template(guild.Id) is not { } template) return;
        foreach (var bot in template.Bots)
            if (guild.GetUser(templates.Bots[bot.Id].ClientId) is { } user && db.GetResource(guild.Id, Kind, bot.Id) == null)
                await JoinedAsync(user);
    }

    private async Task JoinedAsync(SocketGuildUser user)
    {
        var guild = user.Guild;
        if (registry.Template(guild.Id) is not { } template || user.Id == guild.CurrentUser.Id) return;

        var entry = template.Bots.FirstOrDefault(b => templates.Bots[b.Id].ClientId == user.Id);
        if (entry == null)
        {
            var known = templates.Bots.Values.Any(b => b.ClientId == user.Id);
            await logs.WriteAsync(guild, known
                ? $"🤖 {user.Mention} ha entrado, pero esta plantilla no lo configura."
                : $"⚠️ Ha entrado un bot que no está en el catálogo: {user.Mention} (`{user.Username}`). Si no lo has añadido tú, expúlsalo.",
                known ? Embeds.Neutral : Embeds.Bad);
            return;
        }

        var bot = templates.Bots[entry.Id];
        if (registry.Role(guild, template.Server.BotRole) is { } role) await user.AddRoleAsync(role);
        foreach (var name in entry.Channels)
            if (registry.Channel<SocketGuildChannel>(guild, name) is { } channel)
                await channel.AddPermissionOverwriteAsync(user,
                    new OverwritePermissions(channel is SocketVoiceChannel ? TextAccess | VoiceAccess : TextAccess, 0));
        try { await organizer.OrganizeAsync(guild.Id, template, joinedBot: user.Id); }
        catch (Exception ex) { Log.Warn($"No se pudo colocar el rol de {bot.Name}: {ex.Message}"); }
        db.SetResource(guild.Id, Kind, entry.Id, user.Id);

        await RefreshAsync(guild.Id, template);
        if (registry.TextChannel(guild, template.BotsChannel) is { } staff)
            await staff.SendMessageAsync(embed: new EmbedBuilder()
                .WithTitle($"✅ {bot.Name} instalado")
                .WithDescription($"Ya tiene rol{(entry.Channels.Count > 0 ? " y acceso a " + string.Join(", ", entry.Channels.Select(c => registry.Channel<SocketGuildChannel>(guild, c)).OfType<SocketGuildChannel>().Select(c => $"<#{c.Id}>")) : "")}.\n\n" +
                                 "**Lo que falta por hacer en su propio panel:**\n" +
                                 string.Join('\n', bot.NextSteps.Select((s, i) => $"{i + 1}. {s}")))
                .WithUrl(bot.Website).WithColor(Embeds.Good).Build());
    }

    private async Task LeftAsync(SocketGuild guild, SocketUser user)
    {
        if (registry.Template(guild.Id) is not { } template) return;
        if (template.Bots.FirstOrDefault(b => templates.Bots[b.Id].ClientId == user.Id) is not { } entry) return;
        db.RemoveResource(guild.Id, Kind, entry.Id);
        await RefreshAsync(guild.Id, template);
    }

    private async Task RefreshAsync(ulong guildId, ServerTemplate template) =>
        await PublishAsync(await rest.GetGuildAsync(guildId), template, panels);
}
