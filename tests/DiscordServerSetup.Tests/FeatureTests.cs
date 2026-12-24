using System.Text.RegularExpressions;
using DiscordServerSetup.Core;
using DiscordServerSetup.Features;
using DiscordServerSetup.Services;
using DiscordServerSetup.Storage;
using Newtonsoft.Json.Linq;

namespace DiscordServerSetup.Tests;

/// <summary>Módulos del bot usados por miembros simulados, sobre el servidor "barrio" ya montado.</summary>
public partial class FeatureTests
{
    private const string Verified = "✅ Halal";
    private const string Chat = "🐦-tuit-line";
    private const string StaffLog = "📝-logs-sanciones";

    private static JObject Panel(BotFixture bot, ulong guild, string channel) =>
        bot.Discord.MessagesIn(guild, channel).First(m => m["components"]!.Any());

    private static bool Logged(BotFixture bot, ulong guild, string text) =>
        bot.Discord.MessagesIn(guild, StaffLog).Any(m => FakeDiscord.TextOf(m).Contains(text));

    private static void AssertClean(BotFixture bot)
    {
        Assert.Empty(bot.Discord.Unexpected);
        Assert.Empty(bot.Discord.Failures);
    }

    // ---------------------------------------------------------------- entrada

    [Fact]
    public async Task Da_la_bienvenida_y_verifica_con_la_suma()
    {
        await using var bot = new BotFixture();
        var guild = await bot.StartWithGuildAsync();
        var user = bot.Discord.Join(guild, "ahmed");
        await BotFixture.Until(() => bot.Discord.MessagesIn(guild, "👋-aduana").Any(m => ((string)m["content"]!).Contains(user.ToString())), "dé la bienvenida");
        await BotFixture.Until(() => Logged(bot, guild, "ahmed"), "lo registre");

        var panel = Panel(bot, guild, "✅-passport");
        var channel = (ulong)panel["channel_id"]!;
        async Task<string> Ask()
        {
            var token = bot.Discord.Click(guild, user, panel, "verify");
            await BotFixture.Until(() => bot.Discord.Snapshot(() => bot.Discord.InteractionResponses.ContainsKey(token)), "abra el formulario");
            var modal = bot.Discord.InteractionResponses[token];
            Assert.Equal(9, (int)modal["type"]!);
            return modal["data"]!.ToString();
        }

        await Ask();
        Assert.Contains("No es correcto", await bot.ReplyAsync(bot.Discord.SubmitModal(guild, channel, user, "verify:captcha", "answer", "999")));
        Assert.Empty(bot.Discord.RolesOf(guild, user));

        var sum = Sum().Match(await Ask());
        var answer = int.Parse(sum.Groups[1].Value) + int.Parse(sum.Groups[2].Value);
        Assert.Contains("Verificado", await bot.ReplyAsync(bot.Discord.SubmitModal(guild, channel, user, "verify:captcha", "answer", answer.ToString())));
        Assert.Equal([Verified, "🤖 NPC (Lvl 0)"], bot.Discord.RolesOf(guild, user).Order(StringComparer.Ordinal).ToArray());

        // La misma respuesta no sirve dos veces.
        Assert.Contains("No es correcto", await bot.ReplyAsync(bot.Discord.SubmitModal(guild, channel, user, "verify:captcha", "answer", answer.ToString())));
        Assert.Contains("Ya estás verificado", await bot.ReplyAsync(bot.Discord.Click(guild, user, panel, "verify")));
        AssertClean(bot);
    }

    [GeneratedRegex(@"(\d) \+ (\d)")] private static partial Regex Sum();

    [Fact]
    public async Task Las_cuentas_nuevas_no_se_verifican()
    {
        await using var bot = new BotFixture();
        var guild = await bot.StartWithGuildAsync();
        var user = bot.Discord.Join(guild, "alt", accountAgeDays: 1);
        await BotFixture.Until(() => bot.Host.Client.GetGuild(guild).GetUser(user) != null, "entre");
        Assert.Contains("demasiado nueva", await bot.ReplyAsync(bot.Discord.Click(guild, user, Panel(bot, guild, "✅-passport"), "verify")));
    }

    [Fact]
    public async Task Los_autoroles_se_ponen_se_cambian_y_no_dan_roles_ajenos()
    {
        await using var bot = new BotFixture();
        var guild = await bot.StartWithGuildAsync();
        var user = bot.JoinVerified(guild, "fatima", Verified);
        await BotFixture.Until(() => bot.Host.Client.GetGuild(guild).GetUser(user)?.Roles.Count == 2, "entre");
        var panel = Panel(bot, guild, "🎭-roles");
        string Id(string role) => bot.Discord.RoleId(guild, role).ToString();

        Assert.Contains("➕", await bot.ReplyAsync(bot.Discord.Click(guild, user, panel, "roles:region", Id("📍 Madrid"))));
        await BotFixture.Until(() => bot.Host.Client.GetGuild(guild).GetUser(user).Roles.Count == 3, "se actualice");
        Assert.Contains("➖", await bot.ReplyAsync(bot.Discord.Click(guild, user, panel, "roles:region", Id("📍 Andalucía"))));
        Assert.Equal(["✅ Halal", "📍 Andalucía"], bot.Discord.RolesOf(guild, user));
        await BotFixture.Until(() => bot.Host.Client.GetGuild(guild).GetUser(user).Roles.Any(r => r.Name == "📍 Andalucía"), "se actualice");

        // Un cliente modificado podría enviar el ID de un rol de staff.
        await bot.ReplyAsync(bot.Discord.Click(guild, user, panel, "roles:region", Id("👑 Jeque")));
        Assert.DoesNotContain("👑 Jeque", bot.Discord.RolesOf(guild, user));
        AssertClean(bot);
    }

    // ---------------------------------------------------------------- tickets

    [Fact]
    public async Task Un_ticket_se_abre_en_privado_y_se_cierra_con_transcripcion()
    {
        await using var bot = new BotFixture();
        var guild = await bot.StartWithGuildAsync();
        var user = bot.JoinVerified(guild, "youssef", Verified);
        var other = bot.JoinVerified(guild, "curioso", Verified);
        await BotFixture.Until(() => bot.Host.Client.GetGuild(guild).GetUser(other) != null, "entren");
        var panel = Panel(bot, guild, "📩-reclamaciones");

        Assert.Contains("listo", await bot.ReplyAsync(bot.Discord.Click(guild, user, panel, "ticket:open:ayuda")));
        var channel = bot.Discord.Channels(guild).Single(c => ((string)c["name"]!).EndsWith("youssef"));
        var name = (string)channel["name"]!;
        Assert.Equal(bot.Discord.ChannelId(guild, "🎫 OFICINA DE QUEJAS").ToString(), (string)channel["parent_id"]!);
        const ulong view = 1 << 10;
        Assert.Equal(0UL, bot.Discord.Effective(guild, name, Verified) & view);
        Assert.NotEqual(0UL, bot.Discord.Effective(guild, name, "🛡️ Seguridad") & view);
        Assert.Contains(channel["permission_overwrites"]!, o => (string)o["id"]! == user.ToString() && ((ulong)o["allow"]! & view) != 0);

        Assert.Contains("Ya tienes un ticket", await bot.ReplyAsync(bot.Discord.Click(guild, user, panel, "ticket:open:denuncia")));

        await BotFixture.Until(() => bot.Discord.MessagesIn(guild, name).Count > 0, "salude en el ticket");
        bot.Discord.Say(guild, name, user, "Me han robado el tajín");
        var welcome = Panel(bot, guild, name);
        Assert.Contains("Solo puede cerrarlo", await bot.ReplyAsync(bot.Discord.Click(guild, other, welcome, "ticket:close")));

        var ask = bot.Discord.Click(guild, user, welcome, "ticket:close");
        await bot.ReplyAsync(ask);
        bot.Discord.Click(guild, user, bot.Discord.Ephemeral(ask, (ulong)channel["id"]!), "ticket:confirm");
        await BotFixture.Until(() => bot.Discord.Channel(guild, name) == null, "se borre el canal");
        var transcript = Assert.Single(bot.Discord.Files.Values);
        Assert.Contains("Me han robado el tajín", transcript);

        Assert.Contains("listo", await bot.ReplyAsync(bot.Discord.Click(guild, user, panel, "ticket:open:otro")));
        AssertClean(bot);
    }

    // ---------------------------------------------------------------- niveles y economía

    [Fact]
    public async Task Hablar_da_experiencia_y_al_subir_cambia_el_rol()
    {
        await using var bot = new BotFixture();
        var guild = await bot.StartWithGuildAsync();
        var user = bot.JoinVerified(guild, "nadia", Verified);
        await BotFixture.Until(() => bot.Host.Client.GetGuild(guild).GetUser(user) != null, "entre");

        var needed = Enumerable.Range(0, 5).Sum(LevelMath.CostOf);
        bot.Db.AddXp(guild, user, needed - 1);
        bot.Discord.Say(guild, Chat, user, "salam a todos");
        await BotFixture.Until(() => bot.Discord.RolesOf(guild, user).Contains("🛂 Sin Papeles (Lvl 5)"), "gane el rol");
        await BotFixture.Until(() => bot.Discord.MessagesIn(guild, Chat).Any(m => FakeDiscord.TextOf(m).Contains("nivel 5")), "lo anuncie");

        // Enfriamiento: el segundo mensaje no suma.
        var xp = bot.Db.GetXp(guild, user);
        bot.Discord.Say(guild, Chat, user, "otra vez");
        await Task.Delay(150);
        Assert.Equal(xp, bot.Db.GetXp(guild, user));

        Assert.Contains("Nivel 5", await bot.ReplyAsync(bot.Discord.Slash(guild, Chat, user, "nivel")));
        Assert.Contains($"<@{user}>", await bot.ReplyAsync(bot.Discord.Slash(guild, Chat, FakeDiscord.OwnerId, "ranking")));
        AssertClean(bot);
    }

    [Fact]
    public async Task La_voz_da_experiencia_solo_en_compania()
    {
        await using var bot = new BotFixture();
        var guild = await bot.StartWithGuildAsync();
        var (a, b) = (bot.JoinVerified(guild, "uno", Verified), bot.JoinVerified(guild, "dos", Verified));
        var room = bot.Discord.ChannelId(guild, "🎵 Rai & Trap");
        bot.Discord.MoveVoice(guild, a, room);
        await BotFixture.Until(() => bot.Host.Client.GetGuild(guild).GetUser(a)?.VoiceChannel != null, "entre");
        await bot.Get<LevelsFeature>().TickAsync(default);
        Assert.Equal(0, bot.Db.GetXp(guild, a));

        bot.Discord.MoveVoice(guild, b, room);
        await BotFixture.Until(() => bot.Host.Client.GetGuild(guild).GetUser(b)?.VoiceChannel != null, "entre");
        await bot.Get<LevelsFeature>().TickAsync(default);
        Assert.Equal(5, bot.Db.GetXp(guild, a));
        Assert.Equal(5, bot.Db.GetXp(guild, b));
    }

    [Fact]
    public async Task La_economia_completa_funciona()
    {
        await using var bot = new BotFixture();
        var guild = await bot.StartWithGuildAsync();
        var (user, friend) = (bot.JoinVerified(guild, "karim", Verified), bot.JoinVerified(guild, "sara", Verified));
        await BotFixture.Until(() => bot.Host.Client.GetGuild(guild).GetUser(friend) != null, "entren");
        Task<string> Use(string command, params (string, object)[] options) => bot.ReplyAsync(bot.Discord.Slash(guild, Chat, user, command, options));

        Assert.Contains("Racha", await Use("diario"));
        Assert.Contains("Ya has cobrado", await Use("diario"));
        Assert.Contains("Ganas", await Use("trabajar"));
        Assert.Contains("⏳", await Use("trabajar"));
        await Use("crimen");
        Assert.Contains("No tienes tanto", await Use("pagar", ("miembro", friend), ("cantidad", 900_000_000)));

        bot.Db.Deposit(guild, user, 20_000);
        var before = bot.Db.GetBalance(guild, user);
        await Use("pagar", ("miembro", friend), ("cantidad", 1_000));
        Assert.Equal((before - 1_000, 1_000), (bot.Db.GetBalance(guild, user), bot.Db.GetBalance(guild, friend)));

        Assert.Contains("Saldo", await Use("ruleta", ("color", "Rojo"), ("apuesta", 10)));
        Assert.Contains("Saldo", await Use("tragaperras", ("apuesta", 10)));
        Assert.Contains($"<@{user}>", await Use("ricos"));

        // Tienda: el segundo color sustituye al primero.
        async Task<string> Buy(int item)
        {
            var token = bot.Discord.Slash(guild, Chat, user, "tienda");
            await bot.ReplyAsync(token);
            return await bot.ReplyAsync(bot.Discord.Click(guild, user, bot.Discord.Ephemeral(token, bot.Discord.ChannelId(guild, Chat)), "shop:buy", item.ToString()));
        }
        Assert.Contains("Has comprado", await Buy(0));
        await BotFixture.Until(() => bot.Host.Client.GetGuild(guild).GetUser(user).Roles.Any(r => r.Name == "🎨 Flow Rojo"), "se actualice");
        Assert.Contains("Ya tienes", await Buy(0));
        Assert.Contains("Has comprado", await Buy(1));
        Assert.Equal([Verified, "🎨 Flow Azul"], bot.Discord.RolesOf(guild, user));
        Assert.Contains("No tienes dinero", await Buy(5));
        AssertClean(bot);
    }

    // ---------------------------------------------------------------- comunidad

    [Fact]
    public async Task Las_salas_de_voz_se_crean_se_controlan_y_se_borran()
    {
        await using var bot = new BotFixture();
        var guild = await bot.StartWithGuildAsync();
        var user = bot.JoinVerified(guild, "omar", Verified);
        await BotFixture.Until(() => bot.Host.Client.GetGuild(guild).GetUser(user) != null, "entre");
        bot.Discord.MoveVoice(guild, user, bot.Discord.ChannelId(guild, "➕ Crea tu Space"));
        await BotFixture.Until(() => bot.Discord.Channel(guild, "🎙️ Space de omar") != null, "cree la sala");
        var room = bot.Discord.ChannelId(guild, "🎙️ Space de omar");
        await BotFixture.Until(() => bot.Host.Client.GetGuild(guild).GetUser(user).VoiceChannel?.Id == room, "lo mueva");

        const ulong connect = 1 << 20;
        Assert.NotEqual(0UL, bot.Discord.Effective(guild, "🎙️ Space de omar", Verified) & connect);
        Assert.Contains("bloqueada", await bot.ReplyAsync(bot.Discord.Slash(guild, Chat, user, "sala bloquear")));
        Assert.Equal(0UL, bot.Discord.Effective(guild, "🎙️ Space de omar", Verified) & connect);
        Assert.Contains("cambiado", await bot.ReplyAsync(bot.Discord.Slash(guild, Chat, user, "sala limite", ("personas", 4))));
        Assert.Equal(4, (int)bot.Discord.Channel(guild, "🎙️ Space de omar")!["user_limit"]!);
        Assert.Contains("sala temporal tuya", await bot.ReplyAsync(bot.Discord.Slash(guild, Chat, FakeDiscord.OwnerId, "sala abrir")));

        bot.Discord.MoveVoice(guild, user, null);
        await BotFixture.Until(() => bot.Discord.Channels(guild).All(c => (ulong)c["id"]! != room), "borre la sala");
        AssertClean(bot);
    }

    [Fact]
    public async Task Las_confesiones_son_anonimas_y_van_con_calma()
    {
        await using var bot = new BotFixture();
        var guild = await bot.StartWithGuildAsync();
        var user = bot.JoinVerified(guild, "secreto", Verified);
        await BotFixture.Until(() => Logged(bot, guild, "secreto"), "entre");
        var channel = bot.Discord.ChannelId(guild, "🕵️-confesiones");
        Assert.Contains("anónima", await bot.ReplyAsync(bot.Discord.SubmitModal(guild, channel, user, "confess:send", "text", "Me gusta la pizza con piña @everyone")));

        var posted = bot.Discord.MessagesIn(guild, "🕵️-confesiones").Last();
        Assert.Contains("piña", FakeDiscord.TextOf(posted));
        Assert.DoesNotContain(user.ToString(), posted.ToString());
        Assert.DoesNotContain("secreto", posted.ToString());
        Assert.Empty(posted["allowed_mentions"]!["parse"] ?? new JArray());
        Assert.False(Logged(bot, guild, "piña"));
        Assert.Contains("Espera", await bot.ReplyAsync(bot.Discord.SubmitModal(guild, channel, user, "confess:send", "text", "otra")));
    }

    [Fact]
    public async Task Un_sorteo_se_publica_se_apunta_gente_y_se_resuelve_solo()
    {
        await using var bot = new BotFixture();
        var guild = await bot.StartWithGuildAsync();
        var user = bot.JoinVerified(guild, "suerte", Verified);
        await BotFixture.Until(() => bot.Host.Client.GetGuild(guild).GetUser(user) != null, "entre");

        // Un miembro normal no puede crear sorteos aunque fuerce el comando.
        Assert.Contains("❌", await bot.ReplyAsync(bot.Discord.Slash(guild, Chat, user, "sorteo crear", ("premio", "Tajín"), ("duracion", "1h"))));
        Assert.Contains("no es válida", await bot.ReplyAsync(bot.Discord.Slash(guild, Chat, FakeDiscord.OwnerId, "sorteo crear", ("premio", "Tajín"), ("duracion", "ayer"))));
        Assert.Contains("publicado", await bot.ReplyAsync(bot.Discord.Slash(guild, Chat, FakeDiscord.OwnerId, "sorteo crear", ("premio", "Tajín"), ("duracion", "1h"))));

        var post = Panel(bot, guild, "🎁-sadaqa-sorteos");
        Assert.Contains("dentro", await bot.ReplyAsync(bot.Discord.Click(guild, user, post, "giveaway:1")));
        await BotFixture.Until(() => FakeDiscord.TextOf(bot.Discord.MessagesIn(guild, "🎁-sadaqa-sorteos")[0]).Contains("Participantes: 1"), "actualice el contador");

        Assert.Contains("cerrado", await bot.ReplyAsync(bot.Discord.Slash(guild, Chat, FakeDiscord.OwnerId, "sorteo terminar", ("numero", 1))));
        var messages = bot.Discord.MessagesIn(guild, "🎁-sadaqa-sorteos");
        Assert.Contains($"<@{user}>", (string)messages.Last()["content"]!);
        Assert.Empty(messages[0]["components"]!);
        Assert.Contains("ya había terminado", await bot.ReplyAsync(bot.Discord.Slash(guild, Chat, FakeDiscord.OwnerId, "sorteo terminar", ("numero", 1))));
        AssertClean(bot);
    }

    [Fact]
    public async Task Felicita_los_cumpleanos_y_vota_las_sugerencias()
    {
        await using var bot = new BotFixture();
        var guild = await bot.StartWithGuildAsync();
        var user = bot.JoinVerified(guild, "leila", Verified);
        await BotFixture.Until(() => bot.Host.Client.GetGuild(guild).GetUser(user) != null, "entre");
        Assert.Contains("no existe", await bot.ReplyAsync(bot.Discord.Slash(guild, Chat, user, "cumple guardar", ("dia", 31), ("mes", 2))));

        var today = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, BotFixture.Templates.Get("barrio")!.Zone);
        Assert.Contains("Guardado", await bot.ReplyAsync(bot.Discord.Slash(guild, Chat, user, "cumple guardar", ("dia", today.Day), ("mes", today.Month))));
        await bot.Get<BirthdaysFeature>().TickAsync(default);
        Assert.Contains("🎂 Mabrouk (Cumpleañero)", bot.Discord.RolesOf(guild, user));
        if (today.Hour >= 9) Assert.Single(bot.Discord.MessagesIn(guild, "🎂-fiesta-cumpleaños"), m => ((string)m["content"]!).Contains(user.ToString()));

        var post = bot.Discord.Post(guild, "🗳️-majlis-del-pueblo", user, "Más té", "Hace falta más té");
        await BotFixture.Until(() => bot.Discord.Snapshot(() => bot.Discord.Reactions.Count) == 2, "ponga las reacciones");
        Assert.Equal([(post, "👍"), (post, "👎")], bot.Discord.Reactions);
        AssertClean(bot);
    }

    // ---------------------------------------------------------------- moderación

    [Fact]
    public async Task Moderar_respeta_la_jerarquia_y_los_avisos_acumulan_sancion()
    {
        await using var bot = new BotFixture();
        var guild = await bot.StartWithGuildAsync();
        var mod = bot.JoinVerified(guild, "guardia", "🛡️ Seguridad");
        var user = bot.JoinVerified(guild, "gamberro", Verified);
        await BotFixture.Until(() => bot.Host.Client.GetGuild(guild).GetUser(user)?.Roles.Count == 2 && bot.Host.Client.GetGuild(guild).GetUser(mod).Roles.Count == 2, "entren");
        Task<string> Use(ulong who, string command, params (string, object)[] options) => bot.ReplyAsync(bot.Discord.Slash(guild, Chat, who, command, options));

        Assert.Contains("❌", await Use(user, "silenciar", ("miembro", mod), ("duracion", "10m"), ("motivo", "venganza")));
        Assert.Contains("dueño", await Use(mod, "silenciar", ("miembro", FakeDiscord.OwnerId), ("duracion", "10m"), ("motivo", "golpe de estado")));
        Assert.Contains("silenciado", await Use(mod, "silenciar", ("miembro", user), ("duracion", "10m"), ("motivo", "spam")));
        Assert.NotNull(bot.Discord.Member(guild, user)!["communication_disabled_until"]);
        await Use(mod, "quitar-silencio", ("miembro", user));

        for (var i = 1; i <= 3; i++)
        {
            var text = await Use(mod, "aviso poner", ("miembro", user), ("motivo", $"motivo {i}"));
            Assert.Equal(i == 3, text.Contains("Sanción automática"));
        }
        Assert.Contains("motivo 2", await Use(mod, "aviso lista", ("miembro", user)));
        await BotFixture.Until(() => Logged(bot, guild, "motivo 3"), "se registre");

        // La plantilla da el ban a rangos superiores: aquí lo usa el dueño.
        Assert.Contains("baneado", await Use(FakeDiscord.OwnerId, "ban", ("miembro", user), ("motivo", "reincidente")));
        Assert.Null(bot.Discord.Member(guild, user));
        AssertClean(bot);
    }

    [Fact]
    public async Task Limpiar_y_cerrar_un_canal_deja_todo_como_estaba_al_abrirlo()
    {
        await using var bot = new BotFixture();
        var guild = await bot.StartWithGuildAsync();
        var user = bot.JoinVerified(guild, "charlatan", Verified);
        await BotFixture.Until(() => bot.Host.Client.GetGuild(guild).GetUser(user) != null, "entre");
        for (var i = 0; i < 3; i++) bot.Discord.Say(guild, Chat, user, $"mensaje {i}");
        Assert.Contains("3 mensajes", await bot.ReplyAsync(bot.Discord.Slash(guild, Chat, FakeDiscord.OwnerId, "limpiar", ("cantidad", 50))));

        const ulong send = 1 << 11;
        foreach (var channel in new[] { Chat, "📢-minarete" })
        {
            var before = bot.Discord.Effective(guild, channel, Verified) & send;
            await bot.ReplyAsync(bot.Discord.Slash(guild, channel, FakeDiscord.OwnerId, "cerrar-canal"));
            Assert.Equal(0UL, bot.Discord.Effective(guild, channel, Verified) & send);
            await Task.Delay(100);
            await bot.ReplyAsync(bot.Discord.Slash(guild, channel, FakeDiscord.OwnerId, "abrir-canal"));
            Assert.Equal(before, bot.Discord.Effective(guild, channel, Verified) & send);
        }
        AssertClean(bot);
    }

    [Fact]
    public async Task Una_oleada_de_entradas_pausa_las_invitaciones()
    {
        await using var bot = new BotFixture();
        var guild = await bot.StartWithGuildAsync();
        for (var i = 0; i < 10; i++) bot.Discord.Join(guild, $"raid{i}");
        await BotFixture.Until(() => bot.Discord.Guilds[guild]["incidents"] != null, "pause las invitaciones");
        await BotFixture.Until(() => Logged(bot, guild, "Posible raid"), "avise");
    }

    [Fact]
    public async Task Registra_mensajes_borrados_y_editados()
    {
        await using var bot = new BotFixture();
        var guild = await bot.StartWithGuildAsync();
        var user = bot.JoinVerified(guild, "arrepentido", Verified);
        await BotFixture.Until(() => bot.Host.Client.GetGuild(guild).GetUser(user) != null, "entre");
        var id = bot.Discord.Say(guild, Chat, user, "algo feo");
        await BotFixture.Until(() => bot.Db.GetXp(guild, user) > 0, "llegue el mensaje");
        bot.Discord.Dispatch("MESSAGE_DELETE", new JObject { ["id"] = id.ToString(), ["channel_id"] = bot.Discord.ChannelId(guild, Chat).ToString(), ["guild_id"] = guild.ToString() });
        await BotFixture.Until(() => Logged(bot, guild, "algo feo"), "lo registre");
    }

    // ---------------------------------------------------------------- bots externos

    [Fact]
    public async Task El_panel_enlaza_los_bots_y_los_configura_al_entrar()
    {
        await using var bot = new BotFixture();
        var guild = await bot.StartWithGuildAsync();
        var jockie = BotFixture.Templates.Bots["jockie-music"];
        const string panelChannel = "⚙️-config-bots";
        await BotFixture.Until(() => bot.Discord.MessagesIn(guild, panelChannel).Count > 0, "publique el panel");
        JObject BotsPanel() => bot.Discord.MessagesIn(guild, panelChannel).First();

        var links = FakeDiscord.Components(BotsPanel()).Select(c => (string)c["url"]!).ToList();
        Assert.Equal(BotFixture.Templates.Get("barrio")!.Bots.Count, links.Count);
        Assert.Contains(links, l => l.Contains($"client_id={jockie.ClientId}") && l.Contains($"guild_id={guild}"));
        Assert.DoesNotContain(links, l => (ulong.Parse(Regex.Match(l, @"permissions=(\d+)").Groups[1].Value) & 8) != 0);

        var managed = bot.Discord.AddManagedRole(guild, jockie.Name, jockie.ClientId);
        bot.Discord.Join(guild, jockie.Name, bot: true, id: jockie.ClientId, managedRole: managed);
        await BotFixture.Until(() => FakeDiscord.TextOf(BotsPanel()).Contains($"✅ **{jockie.Name}**"), "marque el bot");
        await BotFixture.Until(() => bot.Discord.MessagesIn(guild, panelChannel).Any(m => FakeDiscord.TextOf(m).Contains($"{jockie.Name} instalado")), "dé instrucciones");

        Assert.Contains("🤖 Bots", bot.Discord.RolesOf(guild, jockie.ClientId));
        Assert.Contains(bot.Discord.Channel(guild, "🎵 Rai & Trap")!["permission_overwrites"]!, o => (string)o["id"]! == jockie.ClientId.ToString());
        int Position(string role) => (int)bot.Discord.Roles(guild).Single(r => (string)r["name"]! == role)["position"]!;
        Assert.InRange(Position(jockie.Name), Position(Verified) + 1, Position("🛡️ Seguridad") - 1);
        AssertClean(bot);
    }

    [Fact]
    public async Task No_enlaza_un_bot_cuya_identidad_no_coincide()
    {
        await using var bot = new BotFixture();
        var fake = BotFixture.Templates.Bots["wick"];
        bot.Discord.AddUser(fake.ClientId, "impostor", bot: true, verified: true);
        var guild = await bot.StartWithGuildAsync();
        var panel = bot.Discord.MessagesIn(guild, "⚙️-config-bots").First();
        Assert.DoesNotContain(FakeDiscord.Components(panel), c => ((string)c["url"]!).Contains(fake.ClientId.ToString()));
        Assert.Contains("no he podido comprobar", FakeDiscord.TextOf(panel));
    }

    [Fact]
    public async Task Avisa_si_entra_un_bot_desconocido()
    {
        await using var bot = new BotFixture();
        var guild = await bot.StartWithGuildAsync();
        bot.Discord.Join(guild, "nuker", bot: true);
        await BotFixture.Until(() => Logged(bot, guild, "no está en el catálogo"), "avise");
    }

    // ---------------------------------------------------------------- comandos

    [Theory, MemberData(nameof(BuildTests.TemplateIds), MemberType = typeof(BuildTests))]
    public async Task Ayuda_y_estado_responden_en_todas_las_plantillas(string id)
    {
        await using var bot = new BotFixture(id);
        var guild = await bot.StartWithGuildAsync();
        var channel = BotFixture.Templates.Get(id)!.Server.RulesChannel;
        Assert.Contains("Ayuda", await bot.ReplyAsync(bot.Discord.Slash(guild, channel, FakeDiscord.OwnerId, "ayuda")));
        Assert.Contains("Nada", await bot.ReplyAsync(bot.Discord.Slash(guild, channel, FakeDiscord.OwnerId, "servidor estado")));
        Assert.Contains("❌", await bot.ReplyAsync(bot.Discord.Slash(guild, channel, bot.JoinVerified(guild, "nadie", BotFixture.Templates.Get(id)!.Features.Verification!.Role), "servidor reparar")));
        AssertClean(bot);
    }

    [Fact]
    public async Task La_encuesta_y_la_exportacion_responden()
    {
        await using var bot = new BotFixture();
        var guild = await bot.StartWithGuildAsync();
        var poll = bot.Discord.Slash(guild, Chat, FakeDiscord.OwnerId, "encuesta", ("pregunta", "¿Té o café?"), ("opciones", "Té, Café"));
        await BotFixture.Until(() => bot.Discord.Snapshot(() => bot.Discord.InteractionResponses.ContainsKey(poll)), "responda");
        Assert.Equal(2, bot.Discord.InteractionResponses[poll]["data"]!["poll"]!["answers"]!.Count());
        Assert.Contains("Descomprímela", await bot.ReplyAsync(bot.Discord.Slash(guild, Chat, FakeDiscord.OwnerId, "servidor exportar")));
        AssertClean(bot);
    }
}
