using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using DiscordServerSetup.Models;
using DiscordServerSetup.Services;
using Microsoft.Extensions.DependencyInjection;

namespace DiscordServerSetup.Modules;

/// <summary>Base de los comandos: solo en servidores y con respuestas privadas por defecto.</summary>
[CommandContextType(InteractionContextType.Guild)]
public abstract class GuildModule : InteractionModuleBase<SocketInteractionContext>
{
    protected SocketGuildUser Member => (SocketGuildUser)Context.User;

    protected Task ReplyPrivateAsync(string text) =>
        Context.Interaction.HasResponded
            ? FollowupAsync(text, ephemeral: true, allowedMentions: AllowedMentions.None)
            : RespondAsync(text, ephemeral: true, allowedMentions: AllowedMentions.None);
}

/// <summary>El servidor debe estar montado y su plantilla incluir el módulo indicado.</summary>
public abstract class RequireFeatureAttribute(string name, Func<FeaturesConfig, object?> select) : PreconditionAttribute
{
    public override Task<PreconditionResult> CheckRequirementsAsync(IInteractionContext context, ICommandInfo command, IServiceProvider services)
    {
        var template = context.Guild == null ? null : services.GetRequiredService<GuildRegistry>().Template(context.Guild.Id);
        return Task.FromResult(
            template == null ? PreconditionResult.FromError("Este servidor aún no está montado. Un administrador puede usar /servidor crear.") :
            select(template.Features) == null ? PreconditionResult.FromError($"El módulo de {name} no está activo en este servidor.") :
            PreconditionResult.FromSuccess());
    }
}

public class RequireEconomyAttribute() : RequireFeatureAttribute("economía", f => f.Economy);
public class RequireLevelsAttribute() : RequireFeatureAttribute("niveles", f => f.Levels);
public class RequireBirthdaysAttribute() : RequireFeatureAttribute("cumpleaños", f => f.Birthdays);
public class RequireGiveawaysAttribute() : RequireFeatureAttribute("sorteos", f => f.Giveaways);
public class RequireConfessionsAttribute() : RequireFeatureAttribute("confesiones", f => f.Confessions);
public class RequireTempVoiceAttribute() : RequireFeatureAttribute("salas de voz", f => f.TempVoice);
