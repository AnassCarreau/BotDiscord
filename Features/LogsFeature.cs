using Discord;
using Discord.WebSocket;
using DiscordServerSetup.Core;
using DiscordServerSetup.Services;

namespace DiscordServerSetup.Features;

/// <summary>Registro de actividad para el equipo.</summary>
public class LogsFeature(GuildRegistry registry) : IEventFeature
{
    public void Attach(DiscordSocketClient client)
    {
        client.MessageDeleted += (message, channel) => Log.Background("registro", () => DeletedAsync(message, channel));
        client.MessageUpdated += (before, after, channel) => Log.Background("registro", () => EditedAsync(before, after, channel));
        client.UserJoined += user => Log.Background("registro", () => WriteAsync(user.Guild,
            $"📥 {user.Mention} (`{user.Username}`) ha entrado. Cuenta creada {TimestampTag.FormatFromDateTimeOffset(user.CreatedAt, TimestampTagStyles.Relative)}.", Embeds.Good));
        client.UserLeft += (guild, user) => Log.Background("registro", () => WriteAsync(guild,
            $"📤 {user.Mention} (`{user.Username}`) se ha ido.", Embeds.Attention));
        client.UserBanned += (user, guild) => Log.Background("registro", () => WriteAsync(guild,
            $"🔨 {user.Mention} (`{user.Username}`) ha sido baneado.", Embeds.Bad));
        client.UserUnbanned += (user, guild) => Log.Background("registro", () => WriteAsync(guild,
            $"🕊️ {user.Mention} (`{user.Username}`) ya no está baneado.", Embeds.Good));
        client.GuildMemberUpdated += (before, after) => Log.Background("registro", () => MemberAsync(before, after));
    }

    public async Task WriteAsync(SocketGuild guild, string text, Color? color = null)
    {
        if (registry.TextChannel(guild, registry.Feature(guild.Id, f => f.Logs)?.Channel) is not { } channel) return;
        await channel.SendMessageAsync(
            embed: new EmbedBuilder().WithDescription(Text.Truncate(text, 4000)).WithColor(color ?? Embeds.Neutral).WithCurrentTimestamp().Build(),
            allowedMentions: AllowedMentions.None);
    }

    private async Task DeletedAsync(Cacheable<IMessage, ulong> cached, Cacheable<IMessageChannel, ulong> channel)
    {
        // Sin copia en memoria no se sabe quién lo escribió, así que no aporta nada.
        if (cached.Value is not SocketUserMessage { Author: SocketGuildUser { IsBot: false } author } message) return;
        var files = message.Attachments.Count > 0 ? $"\n📎 {string.Join(", ", message.Attachments.Select(a => a.Filename))}" : "";
        await WriteAsync(author.Guild, $"🗑️ Mensaje de {author.Mention} borrado en <#{channel.Id}>:\n>>> {Shorten(message.Content)}{files}", Embeds.Bad);
    }

    private async Task EditedAsync(Cacheable<IMessage, ulong> cached, SocketMessage after, ISocketMessageChannel channel)
    {
        if (after.Author is not SocketGuildUser { IsBot: false } author || cached.Value is not { } before) return;
        if (before.Content == after.Content) return;   // Discord también avisa al cargar la vista previa de un enlace
        await WriteAsync(author.Guild,
            $"✏️ {author.Mention} ha editado [un mensaje]({after.GetJumpUrl()}) en <#{channel.Id}>.\n**Antes:** {Shorten(before.Content)}\n**Después:** {Shorten(after.Content)}");
    }

    private async Task MemberAsync(Cacheable<SocketGuildUser, ulong> cached, SocketGuildUser after)
    {
        if (cached.Value is not { } before) return;
        var added = after.Roles.Except(before.Roles).ToList();
        var removed = before.Roles.Except(after.Roles).ToList();
        if (added.Count + removed.Count > 0)
            await WriteAsync(after.Guild, $"🎭 Roles de {after.Mention}: " +
                string.Join(" ", added.Select(r => $"+{r.Mention}").Concat(removed.Select(r => $"−{r.Mention}"))));
        if (before.Nickname != after.Nickname)
            await WriteAsync(after.Guild, $"🏷️ {after.Mention}: apodo «{Format.Sanitize(before.Nickname ?? "ninguno")}» → «{Format.Sanitize(after.Nickname ?? "ninguno")}»");
    }

    private static string Shorten(string? text) => string.IsNullOrEmpty(text) ? "*(sin texto)*" : Text.Truncate(text, 1500);
}
