using System.Security.Cryptography;
using System.Text;
using Discord;
using Discord.Rest;
using DiscordServerSetup.Storage;

namespace DiscordServerSetup.Services;

/// <summary>Mensajes fijos con botones. Se editan en lugar de duplicarse cuando cambia la plantilla.</summary>
public class PanelPublisher(Database db)
{
    public async Task PublishAsync(RestGuild guild, string key, string channelName, Embed embed, MessageComponent? components = null)
    {
        if (db.GetResource(guild.Id, "channel", channelName) is not { } channelId ||
            await guild.GetChannelAsync(channelId) is not IMessageChannel channel)
            throw new InvalidOperationException($"No existe el canal '{channelName}' para el panel '{key}'");

        var fingerprint = $"{channelId}:{Fingerprint(embed, components)}";
        if (db.GetResource(guild.Id, "panel", key) is { } messageId)
        {
            var sameContent = db.GetResourceExtra(guild.Id, "panel", key) == fingerprint;
            if (await channel.GetMessageAsync(messageId) is IUserMessage message)
            {
                if (sameContent) return;
                await message.ModifyAsync(m =>
                {
                    m.Embed = embed;
                    m.Components = components ?? new ComponentBuilder().Build();
                });
                db.SetResource(guild.Id, "panel", key, messageId, fingerprint);
                return;
            }
        }

        var sent = await channel.SendMessageAsync(embed: embed, components: components, allowedMentions: AllowedMentions.None);
        db.SetResource(guild.Id, "panel", key, sent.Id, fingerprint);
    }

    private static string Fingerprint(Embed embed, MessageComponent? components)
    {
        var sb = new StringBuilder().Append(embed.Title).Append('|').Append(embed.Description).Append('|').Append(embed.Color);
        foreach (var field in embed.Fields) sb.Append('|').Append(field.Name).Append('=').Append(field.Value);
        foreach (var part in components?.Components.OfType<ActionRowComponent>().SelectMany(r => r.Components) ?? [])
            sb.Append('|').Append(part switch
            {
                ButtonComponent b => $"{b.CustomId}{b.Url}{b.Label}{b.Emote}{b.Style}{b.IsDisabled}",
                SelectMenuComponent s => $"{s.CustomId}{s.Placeholder}{s.MinValues}{s.MaxValues}" +
                                         string.Join(';', s.Options.Select(o => o.Value + o.Label)),
                _ => part.Type.ToString()
            });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))[..16];
    }
}
