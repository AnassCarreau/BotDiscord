using System.Collections.Concurrent;
using Discord;
using Discord.Rest;
using Discord.WebSocket;
using DiscordServerSetup.Core;
using DiscordServerSetup.Models;
using DiscordServerSetup.Services;
using DiscordServerSetup.Storage;

namespace DiscordServerSetup.Features;

/// <summary>Confesiones anónimas. No se guarda ni se registra en ningún sitio quién las escribe.</summary>
public class ConfessionsFeature(GuildRegistry registry, Database db) : IPanelFeature
{
    /// <summary>Solo en memoria, para limitar el ritmo. No se relaciona con el texto.</summary>
    private readonly ConcurrentDictionary<(ulong Guild, ulong User), DateTimeOffset> _nextAllowed = new();

    public async Task<int> PublishAsync(RestGuild guild, ServerTemplate template, PanelPublisher panels)
    {
        if (template.Features.Confessions is not { } config) return 0;
        await panels.PublishAsync(guild, "confessions", config.Channel, Embeds.Panel(template, config), Button());
        return 1;
    }

    public async Task<string> SubmitAsync(SocketGuildUser user, string text)
    {
        if (registry.Template(user.Guild.Id) is not { Features.Confessions: { } config } template ||
            registry.TextChannel(user.Guild, config.Channel) is not { } channel)
            return "Las confesiones no están activas en este servidor.";
        // Publica el bot, así que Discord no aplica los permisos del autor: hay que mirarlos aquí.
        if (!user.GetPermissions(channel).ViewChannel) return "No tienes acceso a las confesiones. Verifícate primero.";
        if (registry.Role(user.Guild, template.Server.MutedRole) is { } muted && user.Roles.Contains(muted))
            return "Estás silenciado: no puedes publicar confesiones.";
        if (string.IsNullOrWhiteSpace(text)) return "La confesión está vacía.";

        var key = (user.Guild.Id, user.Id);
        var now = DateTimeOffset.UtcNow;
        if (_nextAllowed.TryGetValue(key, out var next) && next > now)
            return $"Espera un poco: podrás confesar de nuevo {TimestampTag.FormatFromDateTimeOffset(next, TimestampTagStyles.Relative)}.";
        _nextAllowed[key] = now.AddSeconds(config.CooldownSeconds);

        var embed = new EmbedBuilder()
            .WithTitle($"🕵️ Confesión n.º {db.NextCounter(user.Guild.Id, "confession")}")
            .WithDescription(Text.Truncate(text.Trim(), 2000))
            .WithColor(Embeds.ColorOf(template))
            .Build();
        await channel.SendMessageAsync(embed: embed, components: Button(), allowedMentions: AllowedMentions.None);
        return "Tu confesión se ha publicado de forma anónima. 🤫";
    }

    private static MessageComponent Button() =>
        new ComponentBuilder().WithButton("Confesar algo", "confess:open", ButtonStyle.Secondary, new Emoji("🕵️")).Build();
}
