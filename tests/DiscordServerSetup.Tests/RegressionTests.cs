using Discord;
using DiscordServerSetup.Core;
using DiscordServerSetup.Features;
using DiscordServerSetup.Services;
using DiscordServerSetup.Storage;
using Newtonsoft.Json.Linq;

namespace DiscordServerSetup.Tests;

/// <summary>Fallos encontrados al revisar el código: cada prueba reproduce uno.</summary>
public class RegressionTests
{
    private const string Verified = "✅ Halal";
    private const string Chat = "🐦-tuit-line";
    private const string Giveaways = "🎁-sadaqa-sorteos";

    [Fact]
    public async Task Un_sorteo_vencido_con_el_bot_apagado_conserva_sus_ganadores()
    {
        await using var bot = new BotFixture();
        var guild = await bot.StartWithGuildAsync();
        var user = bot.JoinVerified(guild, "suerte", Verified);
        await BotFixture.Until(() => bot.Host.Client.GetGuild(guild).GetUser(user) != null, "entre");
        await bot.ReplyAsync(bot.Discord.Slash(guild, Chat, FakeDiscord.OwnerId, "sorteo crear", ("premio", "Tajín"), ("duracion", "1h")));
        bot.Db.ToggleEntry(guild, 1, user);
        var id = bot.Db.AddGiveaway(guild, bot.Discord.ChannelId(guild, Giveaways), FakeDiscord.OwnerId, "Msemen", 1, Database.Now + 1);
        bot.Db.ToggleEntry(guild, id, user);
        await bot.StopAsync();
        await Task.Delay(1500);

        bot.Discord.LargeGuilds = true;   // el gateway ya no envía a todos los miembros de golpe
        await bot.StartAsync();
        await BotFixture.Until(() => bot.Discord.MessagesIn(guild, Giveaways).Any(m => ((string)m["content"]!).Contains("Msemen")), "resuelva el sorteo");
        Assert.Contains($"<@{user}>", (string)bot.Discord.MessagesIn(guild, Giveaways).Last()["content"]!);
    }

    [Fact]
    public async Task Una_reparacion_fallida_no_apaga_los_modulos()
    {
        await using var bot = new BotFixture();
        var guild = await bot.StartWithGuildAsync();
        bot.Discord.Handle("DELETE", $"channels/{bot.Discord.ChannelId(guild, "🔥-beef")}", null);
        bot.Discord.Fail = (method, path) => method == "POST" && path == $"guilds/{guild}/channels" ? 403 : null;
        var repair = bot.Discord.Slash(guild, Chat, FakeDiscord.OwnerId, "servidor reparar");
        await BotFixture.Until(() => bot.Discord.Seen(repair).Contains('❌'), "muestre el error");
        Assert.Contains("Nivel 0", await bot.ReplyAsync(bot.Discord.Slash(guild, Chat, FakeDiscord.OwnerId, "nivel")));
    }

    [Fact]
    public async Task Un_silenciado_no_puede_hablar_en_su_propia_sala()
    {
        await using var bot = new BotFixture();
        var guild = await bot.StartWithGuildAsync();
        var user = bot.JoinVerified(guild, "callado", Verified);
        await BotFixture.Until(() => bot.Host.Client.GetGuild(guild).GetUser(user) != null, "entre");
        bot.Discord.MoveVoice(guild, user, bot.Discord.ChannelId(guild, "➕ Crea tu Space"));
        await BotFixture.Until(() => bot.Discord.Channel(guild, "🎙️ Space de callado") != null, "cree la sala");

        const ulong speak = (ulong)GuildPermission.Speak;
        var own = bot.Discord.Channel(guild, "🎙️ Space de callado")!["permission_overwrites"]!.Single(o => (string)o["id"]! == user.ToString());
        Assert.Equal(0UL, (ulong)own["allow"]! & speak);
        Assert.Equal(0UL, bot.Discord.Effective(guild, "🎙️ Space de callado", Verified, "🚫 Haram (Muted)") & speak);
        Assert.NotEqual(0UL, bot.Discord.Effective(guild, "🎙️ Space de callado", Verified) & speak);
    }

    [Fact]
    public async Task Un_ticket_a_medias_no_bloquea_a_nadie_tras_reiniciar()
    {
        await using var bot = new BotFixture();
        var guild = await bot.StartWithGuildAsync();
        var user = bot.JoinVerified(guild, "cliente", Verified);
        Assert.NotNull(bot.Db.OpenTicket(guild, user, "ayuda"));   // se apagó antes de crear el canal
        await bot.StopAsync();
        await bot.StartAsync();
        await BotFixture.Until(() => bot.Host.Client.GetGuild(guild)?.GetUser(user) != null, "conecte");
        var panel = bot.Discord.MessagesIn(guild, "📩-reclamaciones").First(m => m["components"]!.Any());
        Assert.Contains("listo", await bot.ReplyAsync(bot.Discord.Click(guild, user, panel, "ticket:open:ayuda")));
    }

    [Fact]
    public async Task Cerrar_un_canal_funciona_tambien_tras_repararlo()
    {
        await using var bot = new BotFixture();
        var guild = await bot.StartWithGuildAsync();
        const ulong send = (ulong)GuildPermission.SendMessages;
        async Task Use(string command, bool open)
        {
            await bot.ReplyAsync(bot.Discord.Slash(guild, Chat, FakeDiscord.OwnerId, command));
            await BotFixture.Until(() => (bot.Discord.Effective(guild, Chat, Verified) & send) != 0 == open, $"/{command} surta efecto");
            await Task.Delay(100);
        }
        await Use("cerrar-canal", false);
        await Use("servidor reparar", true);
        await BotFixture.Until(() => bot.Discord.MessagesIn(guild, "👮-comisaria").Count(m => FakeDiscord.TextOf(m).Contains("Servidor montado")) == 2, "acabe la reparación");
        await Use("cerrar-canal", false);
        await Use("abrir-canal", true);
    }

    [Fact]
    public async Task El_fallo_de_un_servidor_no_afecta_a_los_demas()
    {
        await using var bot = new BotFixture();
        var (a, b) = (bot.Discord.AddGuild("A"), bot.Discord.AddGuild("B"));
        await bot.StartAsync();
        await bot.WaitReadyAsync(a);
        await bot.WaitReadyAsync(b);
        var today = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, BotFixture.Templates.Get("barrio")!.Zone);
        foreach (var guild in new[] { a, b }) bot.Db.SetBirthday(guild, FakeDiscord.OwnerId, today.Day, today.Month);

        foreach (var broken in new[] { a, b })   // da igual cuál vaya primero
        {
            var other = broken == a ? b : a;
            bot.Discord.Fail = (method, path) => method == "PUT" && path.StartsWith($"guilds/{broken}/members") ? 403 : null;
            await bot.Get<BirthdaysFeature>().TickAsync(default);
            Assert.Contains("🎂 Mabrouk (Cumpleañero)", bot.Discord.RolesOf(other, FakeDiscord.OwnerId));
            bot.Discord.Fail = null;
            bot.Discord.Handle("DELETE", $"guilds/{other}/members/{FakeDiscord.OwnerId}/roles/{bot.Discord.RoleId(other, "🎂 Mabrouk (Cumpleañero)")}", null);
            await BotFixture.Until(() => bot.Host.Client.GetGuild(other).Owner.Roles.All(r => !r.Name.Contains("Mabrouk")), "se actualice");
        }
    }

    [Fact]
    public async Task Un_error_pasajero_no_deja_el_montaje_a_medias()
    {
        await using var bot = new BotFixture();
        await bot.StartAsync();
        bot.Get<GuildSetup>().RetryDelay = TimeSpan.FromMilliseconds(50);
        var guild = bot.Discord.AddGuild();
        var calls = 0;
        bot.Discord.Fail = (method, path) => method == "POST" && path == $"guilds/{guild}/channels" && ++calls == 20 ? 400 : null;
        bot.Discord.InviteBot(guild);
        await bot.WaitReadyAsync(guild);
        var names = bot.Discord.Channels(guild).Where(c => (int)c["type"]! != 4).Select(c => (string)c["name"]!).ToList();
        Assert.Equal(names.Count, names.Distinct().Count());
    }

    [Fact]
    public async Task Comprar_dos_veces_a_la_vez_cobra_una()
    {
        await using var bot = new BotFixture();
        var guild = await bot.StartWithGuildAsync();
        var user = bot.JoinVerified(guild, "rico", Verified);
        await BotFixture.Until(() => bot.Host.Client.GetGuild(guild).GetUser(user) != null, "entre");
        bot.Db.Deposit(guild, user, 3_000_000);
        var menu = bot.Discord.Slash(guild, Chat, user, "tienda");
        await bot.ReplyAsync(menu);
        var message = bot.Discord.Ephemeral(menu, bot.Discord.ChannelId(guild, Chat));
        var clicks = Enumerable.Range(0, 6).Select(_ => bot.Discord.Click(guild, user, message, "shop:buy", "5")).ToList();
        foreach (var click in clicks) await bot.ReplyAsync(click);
        Assert.Equal(2_000_000, bot.Db.GetBalance(guild, user));
    }

    [Fact]
    public async Task Si_falla_el_registro_de_comandos_las_tareas_arrancan_igual()
    {
        await using var bot = new BotFixture();
        var guild = await bot.StartWithGuildAsync();
        var user = bot.JoinVerified(guild, "suerte", Verified);
        var id = bot.Db.AddGiveaway(guild, bot.Discord.ChannelId(guild, Giveaways), FakeDiscord.OwnerId, "Msemen", 1, Database.Now + 1);
        bot.Db.ToggleEntry(guild, id, user);
        await bot.StopAsync();
        await Task.Delay(1500);
        bot.Discord.Fail = (method, path) => method == "PUT" && path.EndsWith("/commands") ? 400 : null;
        await bot.StartAsync();
        await BotFixture.Until(() => bot.Discord.MessagesIn(guild, Giveaways).Any(m => ((string)m["content"]!).Contains("Msemen")), "resuelva el sorteo");
    }

    [Fact]
    public void Con_posiciones_empatadas_manda_el_rol_mas_antiguo()
    {
        Assert.True(RolePlanner.IsBelow((1, 200), (1, 100)));
        Assert.False(RolePlanner.IsBelow((1, 100), (1, 200)));
        Assert.Empty(RolePlanner.Plan([new(100, 1, RoleSlot.Staff, 9), new(200, 1, RoleSlot.Member, 2), new(300, 1, RoleSlot.Member, 1)]));
        Assert.NotEmpty(RolePlanner.Plan([new(100, 1, RoleSlot.Member, 1), new(200, 1, RoleSlot.Staff, 9)]));
    }

    [Fact]
    public async Task Crear_avisa_de_los_ajustes_y_configura_los_bots_que_ya_estaban()
    {
        await using var bot = new BotFixture();
        var guild = bot.Discord.AddGuild(extraChannels: 5);
        var jockie = BotFixture.Templates.Bots["jockie-music"];
        bot.Discord.AddMember(guild, jockie.ClientId, bot.Discord.AddManagedRole(guild, jockie.Name, jockie.ClientId));
        await bot.StartAsync();
        await BotFixture.Until(() => bot.Discord.Commands.Count > 0 && bot.Host.Client.GetGuild(guild) != null, "arranque");

        var token = bot.Discord.Slash(guild, "general", FakeDiscord.OwnerId, "servidor crear", ("plantilla", "barrio"));
        Assert.Contains("permisos de @everyone", await bot.ReplyAsync(token));
        bot.Discord.Click(guild, FakeDiscord.OwnerId, bot.Discord.Ephemeral(token, bot.Discord.ChannelId(guild, "general")), "server:create:barrio");
        await BotFixture.Until(() => bot.Discord.RolesOf(guild, jockie.ClientId).Contains("🤖 Bots"), "configure el bot");
    }

    [Fact]
    public async Task Bloquear_una_sala_sin_permisos_propios_la_bloquea()
    {
        await using var bot = new BotFixture();
        var guild = await bot.StartWithGuildAsync();
        var user = bot.JoinVerified(guild, "omar", Verified);
        await BotFixture.Until(() => bot.Host.Client.GetGuild(guild).GetUser(user) != null, "entre");
        var hub = bot.Discord.ChannelId(guild, "➕ Crea tu Space");
        bot.Discord.Handle("PATCH", $"channels/{hub}", new JObject { ["permission_overwrites"] = new JArray() });
        await BotFixture.Until(() => bot.Host.Client.GetGuild(guild).GetVoiceChannel(hub).PermissionOverwrites.Count == 0, "se actualice");
        bot.Discord.MoveVoice(guild, user, hub);
        await BotFixture.Until(() => bot.Host.Client.GetGuild(guild).GetUser(user).VoiceChannel?.Name == "🎙️ Space de omar", "lo mueva");
        await bot.ReplyAsync(bot.Discord.Slash(guild, Chat, user, "sala bloquear"));
        Assert.Equal(0UL, bot.Discord.Effective(guild, "🎙️ Space de omar", Verified) & (ulong)GuildPermission.Connect);
    }

    [Fact]
    public async Task La_exportacion_conserva_los_foros_y_el_audio()
    {
        await using var bot = new BotFixture();
        var guild = await bot.StartWithGuildAsync();
        var files = await TemplateExporter.ExportAsync(await bot.Host.Client.Rest.GetGuildAsync(guild));
        var forum = JObject.Parse(files["channels.json"]).SelectTokens("$..Channels[*]").Single(c => (string)c["Name"]! == "🗳️-majlis-del-pueblo");
        var original = BotFixture.Templates.Get("barrio")!.AllChannels.Single(c => c.Name == "🗳️-majlis-del-pueblo");
        Assert.Equal(original.ForumTags.Select(t => (t.Name, t.Emoji, t.ModOnly)),
            forum["ForumTags"]!.Select(t => ((string)t["Name"]!, (string?)t["Emoji"], (bool)t["ModOnly"]!)));
        Assert.Equal(original.RequireTag, (bool?)forum["RequireTag"]);
        Assert.Contains("\"Bitrate\": 64000", files["channels.json"]);
    }

    // ---- Revisión de seguridad ----

    [Fact]
    public async Task Ni_un_silenciado_ni_alguien_sin_verificar_publican_a_traves_del_bot()
    {
        await using var bot = new BotFixture();
        var guild = await bot.StartWithGuildAsync();
        var muted = bot.JoinVerified(guild, "callado", Verified);
        var stranger = bot.Discord.Join(guild, "desconocido");
        bot.Discord.Handle("PUT", $"guilds/{guild}/members/{muted}/roles/{bot.Discord.RoleId(guild, "🚫 Haram (Muted)")}", null);
        await BotFixture.Until(() => bot.Host.Client.GetGuild(guild).GetUser(stranger) != null &&
            bot.Host.Client.GetGuild(guild).GetUser(muted)?.Roles.Any(r => r.Name.Contains("Muted")) == true, "entren");

        var before = bot.Discord.MessagesIn(guild, "🕵️-confesiones").Count;
        var channel = bot.Discord.ChannelId(guild, "🕵️-confesiones");
        Assert.Contains("silenciado", await bot.ReplyAsync(bot.Discord.SubmitModal(guild, channel, muted, "confess:send", "text", "hola")));
        Assert.Contains("No tienes acceso", await bot.ReplyAsync(bot.Discord.SubmitModal(guild, channel, stranger, "confess:send", "text", "hola")));
        Assert.Equal(before, bot.Discord.MessagesIn(guild, "🕵️-confesiones").Count);
    }

    [Fact]
    public async Task Una_sala_con_el_nombre_del_registro_no_recibe_el_registro()
    {
        await using var bot = new BotFixture();
        var guild = await bot.StartWithGuildAsync();
        var spy = bot.JoinVerified(guild, "espia", Verified);
        await BotFixture.Until(() => bot.Host.Client.GetGuild(guild).GetUser(spy) != null, "entre");
        const string log = "📝-logs-sanciones";
        bot.Discord.Handle("DELETE", $"channels/{bot.Discord.ChannelId(guild, log)}", null);
        bot.Discord.MoveVoice(guild, spy, bot.Discord.ChannelId(guild, "➕ Crea tu Space"));
        await BotFixture.Until(() => bot.Host.Client.GetGuild(guild).GetUser(spy).VoiceChannel?.Name == "🎙️ Space de espia", "lo mueva");
        await bot.ReplyAsync(bot.Discord.Slash(guild, Chat, spy, "sala nombre", ("nombre", log)));
        await BotFixture.Until(() => bot.Host.Client.GetGuild(guild).VoiceChannels.Any(c => c.Name == log), "la renombre");
        var room = bot.Discord.ChannelId(guild, log);

        Assert.Null(bot.Get<GuildRegistry>().TextChannel(bot.Host.Client.GetGuild(guild), log));
        await bot.Get<LogsFeature>().WriteAsync(bot.Host.Client.GetGuild(guild), "secreto", Color.Red);
        Assert.Empty(bot.Discord.Snapshot(() => bot.Discord.Messages.GetValueOrDefault(room)?.ToList() ?? []));

        // Al reparar se crea un canal de registro nuevo en vez de apropiarse de la sala.
        await bot.ReplyAsync(bot.Discord.Slash(guild, Chat, FakeDiscord.OwnerId, "servidor reparar"));
        await BotFixture.Until(() => bot.Db.GetResource(guild, "channel", log) is { } id && id != room &&
            bot.Discord.Channels(guild).Any(c => (ulong)c["id"]! == id), "recree el registro");
    }

    [Theory]
    [InlineData("barrio"), InlineData("comunidad"), InlineData("estudio"), InlineData("gaming"), InlineData("negocio")]
    public void Donde_no_se_puede_escribir_tampoco_se_abren_hilos(string id)
    {
        var template = BotFixture.Templates.Get(id)!;
        var open = template.AllChannels.Where(c => c.Kind is Models.ChannelKind.Text or Models.ChannelKind.Announcement)
            .SelectMany(c => c.Permissions.Select(p => (c.Name, p.Target, Deny: PermissionParser.Parse(p.Deny))))
            .Where(p => (p.Deny & (ulong)GuildPermission.SendMessages) != 0 && (p.Deny & (ulong)GuildPermission.CreatePublicThreads) == 0);
        Assert.Empty(open);
        Assert.NotNull(template.Server.MutedRole);
    }

    [Fact]
    public void Un_bot_nuevo_solo_mueve_su_propio_rol()
    {
        // De abajo arriba: miembro, propio del servidor, staff, coadministrador; el bot entra abajo del todo.
        PlannedRole[] roles = [new(9, 1, RoleSlot.ExternalBot, 0), new(1, 2, RoleSlot.Member, 1), new(2, 3, RoleSlot.Existing, 0),
            new(3, 4, RoleSlot.Staff, 9), new(4, 5, RoleSlot.ExistingAdmin, 0), new(5, 6, RoleSlot.Existing, 0)];
        Assert.Equal([1UL, 2UL, 9UL, 3UL, 4UL, 5UL], RolePlanner.PlaceBot(roles, 9).OrderBy(p => p.Position).Select(p => p.Id));
        Assert.Empty(RolePlanner.PlaceBot(roles, 77));
        // Al montar, quien ya administraba sigue por encima de los moderadores de la plantilla.
        Assert.Equal(4UL, RolePlanner.Plan(roles).MaxBy(p => p.Position).Id);
    }
}
