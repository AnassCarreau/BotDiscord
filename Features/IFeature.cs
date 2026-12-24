using Discord.Rest;
using Discord.WebSocket;
using DiscordServerSetup.Core;
using DiscordServerSetup.Models;
using DiscordServerSetup.Services;

namespace DiscordServerSetup.Features;

/// <summary>Módulo que publica uno o más paneles con botones al montar el servidor.</summary>
public interface IPanelFeature
{
    /// <returns>Paneles que la plantilla usa.</returns>
    Task<int> PublishAsync(RestGuild guild, ServerTemplate template, PanelPublisher panels);
}

/// <summary>Módulo que reacciona a eventos del gateway.</summary>
public interface IEventFeature
{
    void Attach(DiscordSocketClient client);
}

/// <summary>Módulo con trabajo periódico.</summary>
public interface IScheduledFeature
{
    TimeSpan Interval { get; }

    Task TickAsync(CancellationToken ct);
}

public static class GuildLoop
{
    /// <summary>Recorre los servidores de forma aislada: el fallo de uno no deja sin servicio a los demás.</summary>
    public static async Task ForEachGuildAsync(this DiscordSocketClient client, Func<SocketGuild, Task> work, CancellationToken ct)
    {
        foreach (var guild in client.Guilds)
        {
            ct.ThrowIfCancellationRequested();
            try { await work(guild); }
            catch (Exception ex) when (!ct.IsCancellationRequested) { Log.Error($"Tarea periódica en '{guild.Name}'", ex); }
        }
    }
}
