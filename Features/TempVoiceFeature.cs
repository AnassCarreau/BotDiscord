using Discord;
using Discord.WebSocket;
using DiscordServerSetup.Core;
using DiscordServerSetup.Services;
using DiscordServerSetup.Storage;

namespace DiscordServerSetup.Features;

/// <summary>Al entrar en el canal "generador", crea una sala propia que se borra cuando se vacía.</summary>
public class TempVoiceFeature(GuildRegistry registry, Database db) : IEventFeature
{
    public void Attach(DiscordSocketClient client)
    {
        client.UserVoiceStateUpdated += (user, before, after) => Log.Background("salas de voz", () => MovedAsync(user, before, after));
        client.ChannelDestroyed += channel => Log.Background("salas de voz", () =>
        {
            db.RemoveTempVoice(channel.Id);
            return Task.CompletedTask;
        });
        client.GuildAvailable += guild => Log.Background("limpieza de salas", () => CleanAsync(guild));
    }

    private async Task MovedAsync(SocketUser user, SocketVoiceState before, SocketVoiceState after)
    {
        if (before.VoiceChannel?.Id == after.VoiceChannel?.Id) return;
        if (before.VoiceChannel is { } left) await DeleteIfEmptyAsync(left);
        if (after.VoiceChannel is { } joined && user is SocketGuildUser member) await CreateIfHubAsync(member, joined);
    }

    private async Task CreateIfHubAsync(SocketGuildUser member, SocketVoiceChannel joined)
    {
        var guild = member.Guild;
        if (registry.Feature(guild.Id, f => f.TempVoice) is not { } config) return;
        if (registry.Channel<SocketVoiceChannel>(guild, config.HubChannel) is not { } hub || hub.Id != joined.Id) return;

        // Quien ya tiene sala vuelve a la suya en vez de acumular canales.
        var own = db.GetTempVoices(guild.Id).Where(id => db.GetTempVoiceOwner(id) == member.Id)
            .Select(guild.GetVoiceChannel).OfType<SocketVoiceChannel>().FirstOrDefault();
        if (own != null)
        {
            await member.ModifyAsync(p => p.ChannelId = own.Id);
            return;
        }

        var name = Text.Fill(config.NameFormat, ("nombre", member.DisplayName));
        var room = await guild.CreateVoiceChannelAsync(Text.Truncate(name, 100), p =>
        {
            p.CategoryId = hub.CategoryId;
            // Sin Speak: un permiso de usuario prevalecería sobre el rol de silenciado.
            p.PermissionOverwrites = hub.PermissionOverwrites
                .Append(new Overwrite(member.Id, PermissionTarget.User, new OverwritePermissions(
                    (ulong)(ChannelPermission.ViewChannel | ChannelPermission.Connect), 0)))
                .ToList();
        });
        db.AddTempVoice(room.Id, guild.Id, member.Id);
        try
        {
            await member.ModifyAsync(p => p.ChannelId = room.Id);
        }
        catch
        {
            // Se desconectó antes de moverlo: no dejamos una sala vacía.
            db.RemoveTempVoice(room.Id);
            await room.DeleteAsync();
            throw;
        }
    }

    private async Task DeleteIfEmptyAsync(SocketVoiceChannel channel)
    {
        if (channel.ConnectedUsers.Count > 0 || !db.RemoveTempVoice(channel.Id)) return;
        await channel.DeleteAsync();
    }

    /// <summary>Borra las salas que se vaciaron mientras el bot estaba apagado.</summary>
    private async Task CleanAsync(SocketGuild guild)
    {
        foreach (var id in db.GetTempVoices(guild.Id))
        {
            if (guild.GetVoiceChannel(id) is { } channel) await DeleteIfEmptyAsync(channel);
            else db.RemoveTempVoice(id);
        }
    }

    /// <summary>Sala en la que está el usuario, si es suya.</summary>
    public SocketVoiceChannel? OwnedRoom(SocketGuildUser user) =>
        user.VoiceChannel is { } channel && db.GetTempVoiceOwner(channel.Id) == user.Id ? channel : null;

    /// <summary>Se queda con una sala cuyo dueño ya se ha ido.</summary>
    public string Claim(SocketGuildUser user)
    {
        if (user.VoiceChannel is not { } channel || db.GetTempVoiceOwner(channel.Id) is not { } owner)
            return "No estás en una sala temporal.";
        if (owner == user.Id) return "Esta sala ya es tuya.";
        if (channel.ConnectedUsers.Any(u => u.Id == owner)) return "El dueño de la sala sigue dentro.";
        db.SetTempVoiceOwner(channel.Id, user.Id);
        return "👑 Ahora la sala es tuya.";
    }
}
