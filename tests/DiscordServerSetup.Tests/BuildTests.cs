using Discord;
using DiscordServerSetup.Cli;
using DiscordServerSetup.Core;
using DiscordServerSetup.Models;
using DiscordServerSetup.Services;
using DiscordServerSetup.Storage;

namespace DiscordServerSetup.Tests;

/// <summary>Montaje completo de servidores contra el Discord simulado.</summary>
public class BuildTests
{
    public static TheoryData<string> TemplateIds => new(BotFixture.Templates.All.Keys);

    [Theory, MemberData(nameof(TemplateIds))]
    public async Task Un_servidor_nuevo_se_monta_solo_y_sin_avisos(string templateId)
    {
        await using var bot = new BotFixture(templateId);
        var guild = await bot.StartWithGuildAsync();
        var template = BotFixture.Templates.Get(templateId)!;
        var discord = bot.Discord;

        Assert.Empty(discord.Unexpected);
        Assert.Empty(bot.Discord.Failures);

        // Roles: todos, con los permisos de la plantilla y por debajo del bot.
        foreach (var role in template.Roles)
        {
            var real = discord.Roles(guild).Single(r => (string)r["name"]! == role.Name);
            Assert.Equal(role.GetGuildPermissions().RawValue, (ulong)real["permissions"]!);
        }
        Assert.Equal("MiBot", (string)discord.Roles(guild).MaxBy(r => (int)r["position"]!)!["name"]!);

        // Canales: solo los de la plantilla (los de Discord por defecto desaparecen), con su tipo y permisos.
        Assert.Equal(template.Categories.Count + template.AllChannels.Count(), discord.Channels(guild).Count());
        foreach (var category in template.Categories)
            foreach (var channel in category.Channels)
            {
                // Por ID: el contador de miembros ya puede haber cambiado de nombre.
                var id = bot.Db.GetResource(guild, "channel", channel.Name).ToString();
                var real = discord.Channels(guild).Single(c => (string)c["id"]! == id);
                var type = channel.Kind switch { ChannelKind.Text => 0, ChannelKind.Voice => 2, ChannelKind.Announcement => 5, ChannelKind.Stage => 13, _ => 15 };
                Assert.Equal(type, (int)real["type"]!);
                Assert.Equal(discord.ChannelId(guild, category.Name).ToString(), (string)real["parent_id"]!);
                Assert.Equal(channel.ForumTags.Select(t => t.Name), real["available_tags"]!.Select(t => (string)t["name"]!));
                Assert.Equal(channel.RequireTag == true ? 16 : 0, (int)real["flags"]!);
                Assert.Equal(channel.UserLimit ?? 0, (int)real["user_limit"]!);
                Assert.Equal(PermissionMerger.Merge(category.Permissions, channel.Permissions).Count, real["permission_overwrites"]!.Count());
            }

        // Ajustes, dueño, paneles e informe.
        var settings = discord.Guilds[guild];
        Assert.Contains("COMMUNITY", settings["features"]!.Select(f => (string)f!));
        Assert.NotNull(settings["welcome_screen"]);
        Assert.Equal(discord.ChannelId(guild, template.Server.AfkChannel!).ToString(), (string)settings["afk_channel_id"]!);
        Assert.Contains(template.Server.OwnerRole!, discord.RolesOf(guild, FakeDiscord.OwnerId));
        Assert.Equal(4, settings["automod"]!.Count());
        Assert.Contains(FakeDiscord.Components(discord.MessagesIn(guild, template.Features.Verification!.Channel).First()), c => (string?)c["custom_id"] == "verify");
        await BotFixture.Until(() => discord.MessagesIn(guild, template.Server.UpdatesChannel).Any(m => FakeDiscord.TextOf(m).Contains("https://discord.gg/invita")), "se publique el informe");
        Assert.DoesNotContain("Avisos", FakeDiscord.TextOf(discord.MessagesIn(guild, template.Server.UpdatesChannel).Last()));
    }

    [Theory, MemberData(nameof(TemplateIds))]
    public async Task Sin_verificar_no_se_ve_nada_de_la_comunidad_y_nadie_ve_al_equipo(string id)
    {
        await using var bot = new BotFixture(id);
        var guild = await bot.StartWithGuildAsync();
        var template = BotFixture.Templates.Get(id)!;
        var member = template.Features.Verification!.Role;
        const ulong view = (ulong)GuildPermission.ViewChannel, send = (ulong)GuildPermission.SendMessages;
        bool Can(ulong permission, string channel, params string[] roles) => (bot.Discord.Effective(guild, channel.ToLowerInvariant(), roles) & permission) != 0;

        var staff = template.Categories.Last();
        Assert.All(staff.Channels, c => Assert.False(Can(view, c.Name, member), $"{c.Name} es visible para los miembros"));
        Assert.All(staff.Channels, c => Assert.True(Can(view, c.Name, template.Roles.First(r => r.IsStaff && r.Permissions!.Contains("BanMembers")).Name)));

        Assert.True(Can(view, template.Features.Verification.Channel));
        Assert.False(Can(send, template.Features.Verification.Channel));
        Assert.False(Can(view, template.Features.Verification.Channel, member), "el canal de verificación debe ocultarse al verificarse");
        Assert.False(Can(view, template.Features.Tickets!.Channel));
        Assert.False(Can(view, template.Features.SelfRoles!.Channel));
        Assert.True(Can(view, template.Features.SelfRoles.Channel, member));
        Assert.False(Can(send, template.Features.SelfRoles.Channel, member));
    }

    [Fact]
    public async Task Repetir_el_montaje_no_duplica_nada()
    {
        await using var bot = new BotFixture();
        var guild = await bot.StartWithGuildAsync();
        var before = (bot.Discord.Roles(guild).Count(), bot.Discord.Channels(guild).Count(), bot.Discord.Messages.Values.Sum(m => m.Count(x => x["components"]!.Any())));

        var report = await bot.Get<GuildSetup>().RunAsync(guild, BotFixture.Templates.Get("barrio")!, new BuildOptions());

        Assert.Equal((0, 0, 0), (report.RolesCreated, report.ChannelsCreated, report.CategoriesCreated));
        Assert.Empty(report.Warnings);
        Assert.Equal(before, (bot.Discord.Roles(guild).Count(), bot.Discord.Channels(guild).Count(), bot.Discord.Messages.Values.Sum(m => m.Count(x => x["components"]!.Any()))));
    }

    [Fact]
    public async Task Sin_base_de_datos_reconoce_lo_existente_por_su_nombre()
    {
        await using var bot = new BotFixture();
        var guild = await bot.StartWithGuildAsync();
        bot.Db.ForgetGuild(guild);
        var report = await bot.Get<GuildSetup>().RunAsync(guild, BotFixture.Templates.Get("barrio")!, new BuildOptions());
        Assert.Equal((0, 0, 0), (report.RolesCreated, report.ChannelsCreated, report.CategoriesCreated));
    }

    [Fact]
    public async Task Un_montaje_interrumpido_continua_al_reiniciar()
    {
        await using var bot = new BotFixture();
        var guild = bot.Discord.AddGuild();
        var created = 0;
        bot.Discord.Fail = (method, path) => method == "POST" && path == $"guilds/{guild}/channels" && ++created > 20 ? 403 : null;
        await bot.StartAsync();
        await BotFixture.Until(() => bot.Discord.Rejections.Count > 0, "falle un canal");
        await Task.Delay(200);
        Assert.Equal(GuildState.Building, bot.Db.GetGuild(guild)!.Value.State);
        await bot.StopAsync();

        bot.Discord.Fail = null;
        await bot.StartAsync();
        await bot.WaitReadyAsync(guild);
        var names = bot.Discord.Channels(guild).Where(c => (int)c["type"]! != 4).Select(c => (string)c["name"]!).ToList();
        Assert.Equal(names.Count, names.Distinct().Count());
        Assert.All(BotFixture.Templates.Get("barrio")!.AllChannels, c => Assert.Contains(names, n => Text.Normalize(n) == Text.Normalize(c.Name)));
    }

    [Fact]
    public async Task Un_servidor_con_contenido_no_se_toca()
    {
        await using var bot = new BotFixture();
        var guild = bot.Discord.AddGuild(extraChannels: 5);
        await bot.StartAsync();
        await BotFixture.Until(() => bot.Discord.MessagesIn(guild, "general").Count > 0, "salude");
        await Task.Delay(200);
        Assert.Contains("/servidor crear", FakeDiscord.TextOf(Assert.Single(bot.Discord.MessagesIn(guild, "general"))));
        Assert.Equal(2, bot.Discord.Roles(guild).Count());
        Assert.Null(bot.Db.GetGuild(guild));
    }

    [Fact]
    public async Task En_un_servidor_con_contenido_el_comando_solo_anade()
    {
        await using var bot = new BotFixture("comunidad");
        var guild = bot.Discord.AddGuild(extraChannels: 5);
        await bot.StartAsync();
        await BotFixture.Until(() => bot.Discord.Commands.Count > 0 && bot.Host.Client.GetGuild(guild) != null, "arranque");

        var token = bot.Discord.Slash(guild, "general", FakeDiscord.OwnerId, "servidor crear", ("plantilla", "comunidad"));
        await bot.ReplyAsync(token);
        var preview = bot.Discord.Ephemeral(token, bot.Discord.ChannelId(guild, "general"));
        var click = bot.Discord.Click(guild, FakeDiscord.OwnerId, preview, "server:create:comunidad");
        await bot.WaitReadyAsync(guild);
        await BotFixture.Until(() => bot.Discord.Seen(click).Contains("Servidor montado"), "se muestre el resultado");

        Assert.Contains(bot.Discord.Channels(guild), c => (string)c["name"]! == "general");
        Assert.Equal(5, bot.Discord.Channels(guild).Count(c => ((string)c["name"]!).StartsWith("mi-canal")));
        Assert.Empty(bot.Discord.Unexpected);
    }

    [Fact]
    public async Task Sin_administrador_no_empieza_a_montar()
    {
        await using var bot = new BotFixture();
        var guild = bot.Discord.AddGuild(botIsAdmin: false);
        await bot.StartAsync();
        await BotFixture.Until(() => bot.Host.Client.GetGuild(guild) != null, "conecte");
        await Task.Delay(200);   // el intento automático también se rechaza
        var error = await Assert.ThrowsAsync<SetupException>(() =>
            bot.Get<GuildSetup>().RunAsync(guild, BotFixture.Templates.Get("barrio")!, new BuildOptions()));
        Assert.Contains("Administrador", error.Message);
        Assert.DoesNotContain(bot.Discord.Requests, r => r.StartsWith("POST guilds"));
    }

    [Fact]
    public async Task Si_Comunidad_falla_los_foros_y_anuncios_se_crean_como_texto()
    {
        await using var bot = new BotFixture("gaming");
        var guild = bot.Discord.AddGuild();
        // La primera modificación (ajustes) funciona; la segunda (Comunidad) no.
        var patches = 0;
        bot.Discord.Fail = (method, path) => method == "PATCH" && path == $"guilds/{guild}" && ++patches == 2 ? 403 : null;
        await bot.StartAsync();
        await bot.WaitReadyAsync(guild);
        Assert.Equal(0, (int)bot.Discord.Channel(guild, "💡-sugerencias")!["type"]!);
        Assert.Equal(2, (int)bot.Discord.Channel(guild, "🎤 Retransmisiones")!["type"]!);
        await BotFixture.Until(() => bot.Discord.MessagesIn(guild, "👮-equipo").Any(m => FakeDiscord.TextOf(m).Contains("Sin Comunidad")), "se avise al equipo");
    }

    [Fact]
    public async Task Reparar_restaura_permisos_y_canales_borrados()
    {
        await using var bot = new BotFixture();
        var guild = await bot.StartWithGuildAsync();
        var secret = bot.Discord.ChannelId(guild, "👮-comisaria");
        bot.Discord.Handle("PATCH", $"channels/{secret}", new Newtonsoft.Json.Linq.JObject { ["permission_overwrites"] = new Newtonsoft.Json.Linq.JArray() });
        bot.Discord.Handle("DELETE", $"channels/{bot.Discord.ChannelId(guild, "🔥-beef")}", null);
        bot.Discord.Handle("PATCH", $"guilds/{guild}/roles/{bot.Discord.RoleId(guild, "🎮 Vicioso")}", new Newtonsoft.Json.Linq.JObject { ["permissions"] = "8" });

        var token = bot.Discord.Slash(guild, "🐦-tuit-line", FakeDiscord.OwnerId, "servidor reparar");
        await BotFixture.Until(() => bot.Discord.Seen(token).Contains("3 reparados") || bot.Discord.Seen(token).Contains("2 reparados"), "se repare");

        Assert.NotNull(bot.Discord.Channel(guild, "🔥-beef"));
        Assert.NotEmpty(bot.Discord.Channel(guild, "👮-comisaria")!["permission_overwrites"]!);
        Assert.Equal("0", (string)bot.Discord.Roles(guild).Single(r => (string)r["name"]! == "🎮 Vicioso")["permissions"]!);
    }

    [Fact]
    public async Task Al_invitarlo_en_marcha_monta_el_servidor_una_sola_vez()
    {
        await using var bot = new BotFixture("estudio");
        await bot.StartAsync();
        await BotFixture.Until(() => bot.Discord.Commands.Count > 0, "arranque");
        var guild = bot.Discord.AddGuild();
        bot.Discord.InviteBot(guild);
        await bot.WaitReadyAsync(guild);
        Assert.Empty(bot.Discord.Failures);
        Assert.Single(bot.Discord.Roles(guild), r => (string)r["name"]! == "✅ Miembro");
    }

    [Fact]
    public async Task Activa_los_permisos_de_gateway_en_el_portal()
    {
        await using var bot = new BotFixture();
        await bot.StartAsync();
        Assert.Equal((1 << 15) | (1 << 19), bot.Discord.ApplicationFlags);
    }

    [Fact]
    public async Task Clonar_crea_el_enlace_y_despues_lo_sincroniza()
    {
        await using var bot = new BotFixture("negocio");
        var guild = await bot.StartWithGuildAsync();
        for (var i = 0; i < 2; i++)
            Assert.Contains("https://discord.new/abc123", await SlashFinal(bot, guild, "servidor clonar", "discord.new"));
        Assert.Equal(1, (int)Assert.Single(bot.Discord.Guilds[guild]["templates"]!)["syncs"]!);
    }

    [Fact]
    public async Task Lo_exportado_se_puede_volver_a_cargar()
    {
        await using var bot = new BotFixture();
        var guild = await bot.StartWithGuildAsync();
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var folder = await TemplateExporter.ExportToFolderAsync(await bot.Host.Client.Rest.GetGuildAsync(guild), root.FullName);
            var copy = TemplateStore.LoadFolder(folder);
            var original = BotFixture.Templates.Get("barrio")!;
            Assert.Empty(TemplateValidator.Validate(copy, BotFixture.Templates.Bots));
            Assert.Equal(original.Roles.Count, copy.Roles.Count);
            Assert.Equal(original.AllChannels.Count(), copy.AllChannels.Count());
            Assert.Equal(original.Roles.OrderByDescending(r => r.Position).Select(r => r.Name), copy.Roles.OrderByDescending(r => r.Position).Select(r => r.Name));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task Los_comandos_de_consola_montan_y_reparan_sin_gateway()
    {
        await using var bot = new BotFixture("gaming");
        var guild = bot.Discord.AddGuild();
        async Task<int> Run(string command)
        {
            await using var host = new BotHost(bot.Config, BotFixture.Templates, bot.Discord.Configure, bot.Discord.HttpHandler, restOnly: true);
            return await OneShot.RunAsync(command, host, bot.Config, BotFixture.Templates);
        }

        Assert.Equal(2, await Run("crear"));   // falta indicar el servidor
        bot.Config.GuildId = guild;
        Assert.Equal(0, await Run("invitar"));
        Assert.Equal(0, await Run("crear"));
        var channels = bot.Discord.Channels(guild).Count();
        bot.Discord.Handle("DELETE", $"channels/{bot.Discord.ChannelId(guild, "💬-general")}", null);
        Assert.Equal(0, await Run("reparar"));
        Assert.Equal(channels, bot.Discord.Channels(guild).Count());

        // Y al arrancar el bot después, lo reconoce como ya montado.
        await bot.StartAsync();
        await bot.WaitReadyAsync(guild);
        Assert.Equal(channels, bot.Discord.Channels(guild).Count());
        Assert.Empty(bot.Discord.Failures);
    }

    private static async Task<string> SlashFinal(BotFixture bot, ulong guild, string command, string expected)
    {
        var token = bot.Discord.Slash(guild, bot.Discord.Channels(guild).Select(c => (string)c["name"]!).First(n => n.Contains("general")), FakeDiscord.OwnerId, command);
        await BotFixture.Until(() => bot.Discord.Seen(token).Contains(expected), $"responda /{command}");
        return bot.Discord.Seen(token);
    }
}
