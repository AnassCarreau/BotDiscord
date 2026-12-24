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
    private readonly ConcurrentDictionary<ulong, bool> _inProgress = new();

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
        try
        {
            await RunAsync(guild.Id, template, new BuildOptions(RemoveDefaultChannels: config.Settings.RemoveDefaultChannels),
                step => Log.Info($"   [{guild.Name}] {step}"));
            await externalBots.CatchUpAsync(guild);
        }
        catch (SetupException ex)
        {
            Log.Error($"'{guild.Name}': {ex.Message}");
        }
    }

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
        var channel = guild.SystemChannel ?? guild.TextChannels.OrderBy(c => c.Position)
            .FirstOrDefault(c => guild.CurrentUser.GetPermissions(c).SendMessages);
        if (channel != null)
            await channel.SendMessageAsync(embed: Embeds.Simple(
                "👋 Este servidor ya tiene contenido, así que no lo he tocado.\n" +
                "Un administrador puede usar **/servidor crear** para elegir una plantilla. Solo añade; nunca borra tus canales."));
    }
}
