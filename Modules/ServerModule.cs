using System.IO.Compression;
using Discord;
using Discord.Interactions;
using Discord.Rest;
using Discord.WebSocket;
using DiscordServerSetup.Core;
using DiscordServerSetup.Features;
using DiscordServerSetup.Models;
using DiscordServerSetup.Services;
using DiscordServerSetup.Storage;

namespace DiscordServerSetup.Modules;

[Group("servidor", "Monta y mantiene el servidor")]
[DefaultMemberPermissions(GuildPermission.Administrator)]
[RequireUserPermission(GuildPermission.Administrator)]
public class ServerModule(
    GuildSetup setup, TemplateStore templates, Database db, DiscordRestClient rest, DiscordRawApi api, AppConfig config,
    ExternalBotsFeature externalBots) : GuildModule
{
    [SlashCommand("crear", "Monta el servidor completo a partir de una plantilla")]
    public async Task Create([Summary("plantilla", "Tipo de servidor"), Autocomplete(typeof(TemplateAutocomplete))] string plantilla)
    {
        if (templates.Get(plantilla) is not { } template)
        {
            await ReplyPrivateAsync($"❌ No existe la plantilla «{Format.Sanitize(plantilla)}». Disponibles: {string.Join(", ", templates.All.Keys)}.");
            return;
        }

        var embed = new EmbedBuilder()
            .WithTitle($"{template.Emoji} {template.Name}")
            .WithDescription($"{template.Description}\n\nSe crearán hasta **{template.Roles.Count} roles** y **{template.AllChannels.Count()} canales** " +
                             $"en {template.Categories.Count} categorías. También se activará Comunidad y se configurará AutoMod.\n\n" +
                             "**Tus canales y roles no se borran**, y lo que tenga el mismo nombre se reutiliza.\n\n" +
                             "⚠️ Sí se sustituyen estos ajustes: permisos de @everyone, nivel de verificación, filtro de contenido, notificaciones, " +
                             "idioma, y canales de normas, sistema y ausentes. Los roles que ya tengas quedarán entre los de miembro y los del equipo, y los de administración, por encima.")
            .WithColor(Embeds.ColorOf(template)).Build();
        await RespondAsync(embed: embed, ephemeral: true, components: new ComponentBuilder()
            .WithButton("Montar servidor", $"server:create:{template.Id}", ButtonStyle.Success, new Emoji("🚀")).Build());
    }

    [ComponentInteraction("server:create:*", ignoreGroupNames: true)]
    public async Task ConfirmCreate(string templateId)
    {
        await DeferAsync(ephemeral: true);
        if (templates.Get(templateId) is { } template)
            await BuildAsync(template, new BuildOptions(RemoveDefaultChannels: config.Settings.RemoveDefaultChannels));
        else await ReplyPrivateAsync("❌ Esa plantilla ya no existe.");
    }

    [SlashCommand("reparar", "Recrea lo que falte y restaura permisos, temas y roles de la plantilla")]
    public async Task Repair()
    {
        await DeferAsync(ephemeral: true);
        if (db.GetGuild(Context.Guild.Id) is { } saved && templates.Get(saved.Template) is { } template)
            await BuildAsync(template, new BuildOptions(Repair: true));
        else await ReplyPrivateAsync("❌ Este servidor aún no está montado. Usa /servidor crear.");
    }

    private async Task BuildAsync(ServerTemplate template, BuildOptions options)
    {
        var steps = new List<string>();
        var gate = new SemaphoreSlim(1, 1);
        async Task ShowAsync(Action<MessageProperties> change)
        {
            await gate.WaitAsync();
            // El mensaje puede dejar de existir si se borra el canal donde se usó el comando: el montaje sigue.
            try { await Context.Interaction.ModifyOriginalResponseAsync(change); }
            catch (Exception ex) { Log.Warn($"No se pudo actualizar el progreso: {ex.Message}"); }
            finally { gate.Release(); }
        }

        var empty = new ComponentBuilder().Build();
        try
        {
            var report = await setup.RunAsync(Context.Guild.Id, template, options, step =>
            {
                steps.Add(step);
                var text = string.Join('\n', steps);
                _ = ShowAsync(m => { m.Content = ""; m.Embed = Embeds.Simple(text); m.Components = empty; });
            });
            await ShowAsync(m => { m.Embed = GuildSetup.Describe(template, report); m.Components = empty; });
            await externalBots.CatchUpAsync(Context.Guild);   // bots del catálogo que ya estaban en el servidor
        }
        catch (SetupException ex)
        {
            await ShowAsync(m => { m.Content = ""; m.Embed = Embeds.Simple("❌ " + ex.Message, Embeds.Bad); m.Components = empty; });
        }
    }

    [SlashCommand("estado", "Muestra qué hay montado y qué módulos están activos")]
    public async Task Status()
    {
        if (db.GetGuild(Context.Guild.Id) is not { } saved || templates.Get(saved.Template) is not { } template)
        {
            await ReplyPrivateAsync("Este servidor aún no está montado. Usa /servidor crear.");
            return;
        }

        var missingRoles = template.Roles.Count(r => db.GetResource(Context.Guild.Id, "role", r.Name) is not { } id || Context.Guild.GetRole(id) == null);
        var missingChannels = template.AllChannels.Count(c => db.GetResource(Context.Guild.Id, "channel", c.Name) is not { } id || Context.Guild.GetChannel(id) == null);
        var modules = typeof(FeaturesConfig).GetProperties().Where(p => p.GetValue(template.Features) != null).Select(p => p.Name);
        await RespondAsync(ephemeral: true, embed: new EmbedBuilder()
            .WithTitle($"{template.Emoji} {template.Name}")
            .AddField("Estado", saved.State == GuildState.Ready ? "✅ Montado" : "🏗️ En curso o interrumpido", true)
            .AddField("Faltan", missingRoles + missingChannels == 0 ? "Nada" : $"{missingRoles} roles y {missingChannels} canales. Usa /servidor reparar.", true)
            .AddField("Módulos activos", string.Join(", ", modules))
            .WithColor(missingRoles + missingChannels == 0 ? Embeds.Good : Embeds.Attention).Build());
    }

    [SlashCommand("clonar", "Genera un enlace que crea una copia de este servidor con un clic")]
    public async Task Clone()
    {
        await DeferAsync(ephemeral: true);
        var url = await api.PublishTemplateAsync(Context.Guild.Id, Text.Truncate(Context.Guild.Name, 100), "Plantilla generada por el bot");
        await ReplyPrivateAsync($"🧬 Enlace de copia: {url}\nCopia roles, canales y permisos, no mensajes ni miembros. " +
                                "Invita después al bot al servidor nuevo y usa /servidor crear con la misma plantilla para activar los módulos.");
    }

    [SlashCommand("exportar", "Descarga la estructura de este servidor como plantilla")]
    public async Task Export()
    {
        await DeferAsync(ephemeral: true);
        var files = await TemplateExporter.ExportAsync(await rest.GetGuildAsync(Context.Guild.Id));
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, content) in files)
            {
                await using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                await writer.WriteAsync(content);
            }
        buffer.Position = 0;
        await FollowupWithFileAsync(buffer, "plantilla.zip", "Descomprímela en `Templates/<nombre>/` y reinicia el bot.", ephemeral: true);
    }
}

public class TemplateAutocomplete(TemplateStore templates) : AutocompleteHandler
{
    public override Task<AutocompletionResult> GenerateSuggestionsAsync(
        IInteractionContext context, IAutocompleteInteraction interaction, IParameterInfo parameter, IServiceProvider services)
    {
        var typed = interaction.Data.Current.Value?.ToString() ?? "";
        return Task.FromResult(AutocompletionResult.FromSuccess(templates.All.Values
            .Where(t => t.Id.Contains(typed, StringComparison.OrdinalIgnoreCase) || t.Name.Contains(typed, StringComparison.OrdinalIgnoreCase))
            .Take(25)
            .Select(t => new AutocompleteResult(Text.Truncate($"{t.Emoji} {t.Name} — {t.Description}", 100), t.Id))));
    }
}
