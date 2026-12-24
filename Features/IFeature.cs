using Discord.Rest;
using Discord.WebSocket;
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
