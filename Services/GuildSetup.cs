using System.Collections.Concurrent;
using Discord;
using Discord.Rest;
using Discord.WebSocket;
using DiscordServerSetup.Core;
using DiscordServerSetup.Features;
using DiscordServerSetup.Models;
using DiscordServerSetup.Storage;

namespace DiscordServerSetup.Services;

/// <summary>Decide qué hacer con cada servidor en el que está el bot y publica el resultado del montaje.</summary>
public class GuildSetup(
    AppConfig config, Database db, TemplateStore templates, ServerBuilder builder,
    DiscordRestClient rest, ExternalBotsFeature externalBots)
{
    private const int MaxAttempts = 3;
    private readonly ConcurrentDictionary<ulong, bool> _inProgress = new();

    /// <summary>Espera antes de reintentar un montaje que ha fallado. Crece con cada intento.</summary>
    internal TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(15);

    public async Task HandleAsync(SocketGuild guild, bool justJoined)
    {
        // Al entrar en un servidor llegan dos eventos seguidos (JoinedGuild y GuildAvailable).
        if (!_inProgress.TryAdd(guild.Id, true)) return;
        try { await SetUpAsync(guild, justJoined); }
        finally { _inProgress.TryRemove(guild.Id, out _); }
    }

    private async Task SetUpAsync(SocketGuild guild, bool justJoined)
    {
        var saved = db.GetGuild(guild.Id);
        if (saved is { State: GuildState.Ready } ready && templates.Get(ready.Template) is { } current)
        {
            // Ya montado: solo se ponen al día los paneles por si la plantilla ha cambiado.
            var warnings = new List<string>();
            await builder.PublishPanelsAsync(await rest.GetGuildAsync(guild.Id), current, warnings);
            warnings.ForEach(Log.Warn);
            await externalBots.CatchUpAsync(guild);
            return;
        }

        var requested = guild.Id == config.GuildId;
        var interrupted = saved is { State: GuildState.Building };
        var fresh = config.Settings.AutoSetupNewGuilds && ServerBuilder.IsFresh(guild.Channels, guild.MemberCount);
        if (!requested && !interrupted && !fresh)
        {
            if (justJoined || guild.CurrentUser.JoinedAt > DateTimeOffset.UtcNow.AddMinutes(-1)) await GreetAsync(guild);
            return;
        }

        var templateId = interrupted ? saved!.Value.Template : config.Template;
        if (templates.Get(templateId) is not { } template)
        {
            Log.Error($"La plantilla '{templateId}' no existe o no es válida. Usa el comando 'validar'.");
            return;
        }

        Log.Info($"🏗️ Montando '{guild.Name}' con la plantilla {template.Name}{(interrupted ? " (continuando)" : "")}...");
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await RunAsync(guild.Id, template, new BuildOptions(RemoveDefaultChannels: config.Settings.RemoveDefaultChannels),
                    step => Log.Info($"   [{guild.Name}] {step}"));
                break;
            }
            catch (SetupException ex)
            {
                Log.Error($"'{guild.Name}': {ex.Message}");
                return;
            }
            catch (Exception ex) when (attempt < MaxAttempts)
            {
                Log.Warn($"'{guild.Name}': {ex.Message}. Continúo en {RetryDelay * attempt:g}.");
                await Task.Delay(RetryDelay * attempt);
            }
            catch (Exception ex)
            {
                Log.Error($"No se pudo terminar de montar '{guild.Name}'", ex);
                if (WritableChannel(guild) is { } channel)
                    await channel.SendMessageAsync(embed: Embeds.Simple(
                        "❌ No he podido terminar de montar el servidor. Usa **/servidor crear** para continuar donde se quedó.", Embeds.Bad));
                return;
            }
        }
        await externalBots.CatchUpAsync(guild);
    }

    private static SocketTextChannel? WritableChannel(SocketGuild guild) =>
        guild.SystemChannel ?? guild.TextChannels.OrderBy(c => c.Position).FirstOrDefault(c => guild.CurrentUser.GetPermissions(c).SendMessages);

    public async Task<BuildReport> RunAsync(ulong guildId, ServerTemplate template, BuildOptions options, Action<string>? progress = null)
    {
        var report = await builder.BuildAsync(guildId, template, options, progress);
        try { await PostReportAsync(guildId, template, report); }
        catch (Exception ex) { Log.Warn($"No se pudo publicar el informe: {ex.Message}"); }
        return report;
    }

    private async Task PostReportAsync(ulong guildId, ServerTemplate template, BuildReport report)
    {
        if (db.GetResource(guildId, "channel", template.Server.UpdatesChannel) is not { } id) return;
        var guild = await rest.GetGuildAsync(guildId);
        if (await guild.GetChannelAsync(id) is IMessageChannel channel)
            await channel.SendMessageAsync(embed: Describe(template, report));
    }

    public static Embed Describe(ServerTemplate template, BuildReport report)
    {
        var embed = new EmbedBuilder()
            .WithTitle($"{template.Emoji} Servidor montado con «{template.Name}»")
            .WithDescription(report.ToString())
            .WithColor(report.Warnings.Count == 0 ? Embeds.Good : Embeds.Attention);
        if (report.InviteUrl != null) embed.AddField("🔗 Invitación permanente", report.InviteUrl);
        if (report.Warnings.Count > 0)
            embed.AddField("⚠️ Avisos", Text.Truncate(string.Join('\n', report.Warnings.Select(w => "• " + w)), 1000));
        return embed.Build();
    }

    private async Task GreetAsync(SocketGuild guild)
    {
        if (!db.TryPublish(guild.Id, "greeting", $"{guild.CurrentUser.JoinedAt:O}")) return;
        if (WritableChannel(guild) is { } channel)
            await channel.SendMessageAsync(embed: Embeds.Simple(
                "👋 Este servidor ya tiene contenido, así que no lo he tocado.\n" +
                "Un administrador puede usar **/servidor crear** para elegir una plantilla. No borra nada tuyo, y antes de empezar te enseña qué va a cambiar."));
    }
}
