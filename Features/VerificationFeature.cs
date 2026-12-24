using System.Collections.Concurrent;
using Discord;
using Discord.Rest;
using Discord.WebSocket;
using DiscordServerSetup.Core;
using DiscordServerSetup.Models;
using DiscordServerSetup.Services;

namespace DiscordServerSetup.Features;

/// <summary>Verificación con botón, antigüedad mínima de cuenta y una suma como captcha.</summary>
public class VerificationFeature(GuildRegistry registry, LevelsFeature levels) : IPanelFeature
{
    private static readonly TimeSpan ChallengeLifetime = TimeSpan.FromMinutes(5);
    private readonly ConcurrentDictionary<(ulong Guild, ulong User), (int Answer, DateTimeOffset Expires)> _challenges = new();

    public async Task<int> PublishAsync(RestGuild guild, ServerTemplate template, PanelPublisher panels)
    {
        if (template.Features.Verification is not { } config) return 0;
        await panels.PublishAsync(guild, "verification", config.Channel, Embeds.Panel(template, config),
            new ComponentBuilder().WithButton(config.Button, "verify", ButtonStyle.Success).Build());
        return 1;
    }

    /// <summary>Motivo por el que el usuario no puede verificarse, o null si puede.</summary>
    public string? Reject(SocketGuildUser user, VerificationConfig config)
    {
        if (registry.Role(user.Guild, config.Role) is not { } role) return "No encuentro el rol de verificación. Avisa al equipo.";
        if (user.Roles.Contains(role)) return "Ya estás verificado. ✅";
        var age = DateTimeOffset.UtcNow - user.CreatedAt;
        if (age.TotalDays < config.MinAccountAgeDays)
            return $"Tu cuenta de Discord es demasiado nueva: necesita al menos {config.MinAccountAgeDays} días. " +
                   $"Vuelve a intentarlo {TimestampTag.FormatFromDateTimeOffset(user.CreatedAt.AddDays(config.MinAccountAgeDays), TimestampTagStyles.Relative)}.";
        return null;
    }

    public Modal CreateChallenge(SocketGuildUser user)
    {
        foreach (var expired in _challenges.Where(c => c.Value.Expires < DateTimeOffset.UtcNow))
            _challenges.TryRemove(expired);

        var (a, b) = (Casino.Between(2, 9), Casino.Between(2, 9));
        // La respuesta se queda en el servidor: en el modal solo viaja la pregunta.
        _challenges[(user.Guild.Id, user.Id)] = (a + b, DateTimeOffset.UtcNow + ChallengeLifetime);
        return new ModalBuilder("Verificación", "verify:captcha")
            .AddTextInput($"¿Cuánto es {a} + {b}?", "answer", minLength: 1, maxLength: 4, required: true)
            .Build();
    }

    public bool CheckChallenge(SocketGuildUser user, string? answer) =>
        _challenges.TryRemove((user.Guild.Id, user.Id), out var challenge) &&
        challenge.Expires > DateTimeOffset.UtcNow &&
        int.TryParse(answer?.Trim(), out var value) && value == challenge.Answer;

    public async Task VerifyAsync(SocketGuildUser user, VerificationConfig config)
    {
        await user.AddRoleAsync(registry.Role(user.Guild, config.Role)!);
        await levels.SyncRolesAsync(user);   // rol inicial, si la plantilla premia el nivel 0
    }
}
