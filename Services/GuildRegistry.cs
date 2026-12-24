using Discord;
using Discord.WebSocket;
using DiscordServerSetup.Core;
using DiscordServerSetup.Models;
using DiscordServerSetup.Storage;

namespace DiscordServerSetup.Services;

/// <summary>
/// Traduce los nombres de la plantilla a los canales y roles reales del servidor. Usa el ID guardado al
/// crearlos, así que siguen funcionando aunque alguien los renombre.
/// </summary>
public class GuildRegistry(Database db, TemplateStore templates)
{
    public ServerTemplate? Template(ulong guildId) =>
        db.GetGuild(guildId) is { State: GuildState.Ready } guild ? templates.Get(guild.Template) : null;

    /// <summary>Configuración de un módulo, o null si el servidor no está montado o no lo usa.</summary>
    public T? Feature<T>(ulong guildId, Func<FeaturesConfig, T?> select) where T : class =>
        Template(guildId) is { } template ? select(template.Features) : null;

    public T? Channel<T>(SocketGuild guild, string? name) where T : class, IGuildChannel
    {
        if (string.IsNullOrEmpty(name)) return null;
        if (db.GetResource(guild.Id, "channel", name) is { } id && guild.GetChannel(id) is T known) return known;
        var wanted = Text.Normalize(name);
        return guild.Channels.OfType<T>().FirstOrDefault(c => Text.Normalize(c.Name) == wanted);
    }

    public SocketTextChannel? TextChannel(SocketGuild guild, string? name) => Channel<SocketTextChannel>(guild, name);

    public SocketRole? Role(SocketGuild guild, string? name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        if (db.GetResource(guild.Id, "role", name) is { } id && guild.GetRole(id) is { } known) return known;
        var wanted = Text.Normalize(name);
        return guild.Roles.FirstOrDefault(r => !r.IsManaged && Text.Normalize(r.Name) == wanted);
    }

    public List<SocketRole> Roles(SocketGuild guild, IEnumerable<string> names) =>
        names.Select(n => Role(guild, n)).OfType<SocketRole>().ToList();
}
