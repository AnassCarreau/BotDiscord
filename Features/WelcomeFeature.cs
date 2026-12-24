using Discord;
using Discord.Rest;
using Discord.WebSocket;
using DiscordServerSetup.Core;
using DiscordServerSetup.Models;
using DiscordServerSetup.Services;

namespace DiscordServerSetup.Features;

/// <summary>Bienvenidas, despedidas y panel de normas.</summary>
public class WelcomeFeature(GuildRegistry registry) : IEventFeature, IPanelFeature
{
    public void Attach(DiscordSocketClient client)
    {
        client.UserJoined += user => Log.Background("bienvenida", () => JoinedAsync(user));
        client.UserLeft += (guild, user) => Log.Background("despedida", () => LeftAsync(guild, user));
    }

    public async Task<int> PublishAsync(RestGuild guild, ServerTemplate template, PanelPublisher panels)
    {
        if (template.Features.Rules is not { } rules) return 0;
        await panels.PublishAsync(guild, "rules", rules.Channel, Embeds.Panel(template, rules));
        return 1;
    }

    private async Task JoinedAsync(SocketGuildUser user)
    {
        if (user.IsBot || registry.Template(user.Guild.Id) is not { Features.Welcome: { } config } template) return;

        if (registry.Role(user.Guild, config.AutoRole) is { } role) await user.AddRoleAsync(role);

        if (registry.TextChannel(user.Guild, config.Channel) is not { } channel) return;
        var embed = new EmbedBuilder()
            .WithTitle(Fill(config.Title, user.Guild, user))
            .WithDescription(Fill(config.Message, user.Guild, user))
            .WithThumbnailUrl(user.GetDisplayAvatarUrl(size: 256))
            .WithColor(Embeds.ColorOf(template))
            .WithFooter($"Miembro n.º {user.Guild.MemberCount}")
            .Build();
        await channel.SendMessageAsync(user.Mention, embed: embed, allowedMentions: new AllowedMentions { UserIds = [user.Id] });
    }

    private async Task LeftAsync(SocketGuild guild, SocketUser user)
    {
        if (user.IsBot || registry.Feature(guild.Id, f => f.Welcome) is not { Goodbye: { Length: > 0 } goodbye } config) return;
        if (registry.TextChannel(guild, config.Channel) is { } channel)
            await channel.SendMessageAsync(Fill(goodbye, guild, user), allowedMentions: AllowedMentions.None);
    }

    private static string Fill(string text, SocketGuild guild, SocketUser user) => Text.Fill(text,
        ("usuario", user.Mention),
        ("nombre", Format.Sanitize(user.GlobalName ?? user.Username)),
        ("servidor", guild.Name),
        ("miembros", guild.MemberCount.ToString()));
}
