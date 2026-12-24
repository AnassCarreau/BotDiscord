using Discord;
using DiscordServerSetup.Core;
using DiscordServerSetup.Features;
using DiscordServerSetup.Models;
using DiscordServerSetup.Services;
using DiscordServerSetup.Storage;
using Newtonsoft.Json.Linq;

namespace DiscordServerSetup.Tests;

public class UnitTests
{
    [Fact]
    public void Todas_las_plantillas_son_validas()
    {
        Assert.Empty(BotFixture.Templates.Invalid);
        Assert.Equal(5, BotFixture.Templates.All.Count);
    }

    [Fact]
    public void El_validador_detecta_referencias_rotas_y_roles_peligrosos()
    {
        ServerTemplate Load() => TemplateStore.LoadFolder(Path.Combine(BotFixture.Root, "Templates", "barrio"));
        List<string> Problems(Action<ServerTemplate> change)
        {
            var t = Load();
            change(t);
            return TemplateValidator.Validate(t, BotFixture.Templates.Bots);
        }

        Assert.Empty(Problems(_ => { }));
        Assert.Contains(Problems(t => t.Features.Logs!.Channel = "no-existe"), p => p.Contains("no-existe"));
        Assert.Contains(Problems(t => t.Roles.Single(r => r.Name == "📍 Madrid").Permissions = ["BanMembers"]), p => p.Contains("se consigue solo"));
        Assert.Contains(Problems(t => t.Roles[0].Permissions = ["VolarMuyAlto"]), p => p.Contains("permiso desconocido"));
        Assert.Contains(Problems(t => t.Server.EveryonePermissions = ["Administrator"]), p => p.Contains("@everyone"));
        Assert.Contains(Problems(t => t.Bots[0].Id = "bot-raro"), p => p.Contains("bots.json"));
        Assert.Contains(Problems(t => t.Features.TempVoice!.HubChannel = "👋-aduana"), p => p.Contains("es de tipo"));
    }

    [Fact]
    public void El_catalogo_de_bots_pide_permisos_validos_y_nunca_administrador()
    {
        foreach (var bot in BotFixture.Templates.Bots.Values)
        {
            Assert.True(bot.MatchesUsername(bot.Name), bot.Name);
            Assert.Equal(0UL, PermissionParser.Parse(bot.Permissions) & (ulong)GuildPermission.Administrator);
            Assert.True(Uri.TryCreate(bot.Website, UriKind.Absolute, out var url) && url.Scheme == "https", bot.Name);
        }
        Assert.Equal(BotFixture.Templates.Bots.Count, BotFixture.Templates.Bots.Values.Select(b => b.ClientId).Distinct().Count());
    }

    [Theory]
    [InlineData("🎮-Zona Gamer", "🎮-zona-gamer")]
    [InlineData("🗣️ Voz", "🗣-voz")]
    [InlineData("  General  -  chat ", "general-chat")]
    public void Normaliza_los_nombres_como_discord(string a, string b) => Assert.Equal(Text.Normalize(b), Text.Normalize(a));

    [Theory]
    [InlineData("30m", 1800)]
    [InlineData("1d12h", 129600)]
    [InlineData("2 horas", 7200)]
    [InlineData("1 semana", 604800)]
    [InlineData("10 días", 864000)]
    public void Lee_duraciones(string text, int seconds)
    {
        Assert.True(Text.TryParseDuration(text, out var duration));
        Assert.Equal(seconds, duration.TotalSeconds);
    }

    [Theory]
    [InlineData("")] [InlineData("ayer")] [InlineData("10")] [InlineData("0m")] [InlineData("5 metros")] [InlineData("999999d")]
    public void Rechaza_duraciones_raras(string text) => Assert.False(Text.TryParseDuration(text, out _));

    [Fact]
    public void Los_marcadores_no_se_expanden_dos_veces() =>
        Assert.Equal("Hola {servidor} en X", Text.Fill("Hola {nombre} en {servidor}", ("nombre", "{servidor}"), ("servidor", "X")));

    [Fact]
    public void Los_permisos_del_canal_corrigen_los_de_su_categoria()
    {
        var merged = PermissionMerger.Merge(
            [new() { Target = "@everyone", Deny = ["ViewChannel"] }, new() { Target = "Rol", Allow = ["ViewChannel", "SendMessages"] }],
            [new() { Target = "everyone", Allow = ["ViewChannel"] }, new() { Target = "Rol", Deny = ["SendMessages"] }]);
        var everyone = merged.Single(o => o.IsEveryone);
        var role = merged.Single(o => o.Target == "Rol");
        Assert.Equal(((ulong)ChannelPermission.ViewChannel, 0UL), (everyone.Allow, everyone.Deny));
        Assert.Equal(((ulong)ChannelPermission.ViewChannel, (ulong)ChannelPermission.SendMessages), (role.Allow, role.Deny));
        Assert.Throws<FormatException>(() => PermissionParser.Parse(["Inventado"]));
    }

    [Fact]
    public void Ordena_miembros_existentes_bots_y_staff()
    {
        PlannedRole[] roles =
        [
            new(1, 4, RoleSlot.Staff, 10), new(2, 3, RoleSlot.ExternalBot, 0), new(3, 2, RoleSlot.Existing, 0), new(4, 1, RoleSlot.Member, 1), new(5, 5, RoleSlot.Member, 2)
        ];
        Assert.Equal([4UL, 5UL, 3UL, 2UL, 1UL], RolePlanner.Plan(roles).OrderBy(p => p.Position).Select(p => p.Id));
        Assert.Empty(RolePlanner.Plan([new(1, 1, RoleSlot.Member, 1), new(2, 2, RoleSlot.Staff, 1)]));
    }

    [Fact]
    public void Los_niveles_siguen_la_curva()
    {
        Assert.Equal((0, 99L, 100L), LevelMath.Progress(99));
        Assert.Equal((1, 0L, 155L), LevelMath.Progress(100));
        Assert.Equal(2, LevelMath.LevelFor(255));
    }

    [Fact]
    public void La_casa_siempre_gana_un_poco()
    {
        var n = Casino.Symbols.Length;
        var slots = 0L;
        for (var a = 0; a < n; a++) for (var b = 0; b < n; b++) for (var c = 0; c < n; c++) slots += Casino.SlotsPayout(a, b, c, 100);
        Assert.InRange(slots / (double)(n * n * n * 100), 0.85, 0.95);
        foreach (var bet in Enum.GetValues<Casino.Bet>())
            Assert.Equal(36 / 37.0, Enumerable.Range(0, 37).Sum(x => Casino.RoulettePayout(x, bet, 100)) / 3700.0, 3);
        Assert.Equal(3, Casino.Draw([1, 2, 3, 3, 3], 10).Count);
    }

    [Fact]
    public void Las_variables_de_entorno_ganan_al_archivo()
    {
        var env = new Dictionary<string, string> { ["DISCORD_TOKEN"] = " abc ", ["DISCORD_GUILD_ID"] = "42", ["BOT_TEMPLATE"] = "gaming", ["BOT_AUTO_SETUP"] = "false" };
        var config = ConfigLoader.Apply(new AppConfig { Token = "viejo" }, k => env.GetValueOrDefault(k));
        Assert.Equal(("abc", 42UL, "gaming", false), (config.Token, config.GuildId, config.Template, config.Settings.AutoSetupNewGuilds));
        Assert.Throws<FormatException>(() => ConfigLoader.Apply(new AppConfig(), k => k == "DISCORD_GUILD_ID" ? "hola" : null));
    }

    // ---------------------------------------------------------------- base de datos

    private static void WithDatabase(Action<Database> test)
    {
        var path = Path.Combine(Path.GetTempPath(), $"bot-{Guid.NewGuid():N}.db");
        try { test(new Database(path)); }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            foreach (var suffix in new[] { "", "-wal", "-shm" }) File.Delete(path + suffix);
        }
    }

    [Fact]
    public void El_dinero_no_se_duplica_con_operaciones_simultaneas() => WithDatabase(db =>
    {
        db.Deposit(1, 1, 1000);
        Parallel.For(0, 40, i => { if (i % 2 == 0) db.Transfer(1, 1, 2, 100); else db.TryWithdraw(1, 1, 100); });
        Assert.Equal(0, db.GetBalance(1, 1));
        Assert.InRange(db.GetBalance(1, 2), 0, 1000);
        Assert.Null(db.Bet(1, 1, 50, 500));
        Assert.Equal(0, db.WithdrawUpTo(1, 1, 50));
    });

    [Fact]
    public void Solo_hay_un_ticket_abierto_por_persona() => WithDatabase(db =>
    {
        var opened = 0;
        Parallel.For(0, 10, _ => { if (db.OpenTicket(1, 7, "ayuda") != null) Interlocked.Increment(ref opened); });
        Assert.Equal(1, opened);
    });

    [Fact]
    public void La_racha_diaria_sube_y_se_pierde() => WithDatabase(db =>
    {
        Assert.Equal((100L, 1), db.ClaimDaily(1, 1, 10, 100));
        Assert.Null(db.ClaimDaily(1, 1, 10, 100));
        Assert.Equal((110L, 2), db.ClaimDaily(1, 1, 11, 100));
        Assert.Equal((100L, 1), db.ClaimDaily(1, 1, 13, 100));
    });

    // ---------------------------------------------------------------- contenidos

    [Fact]
    public void Extrae_solo_los_juegos_gratis_ahora()
    {
        static JObject Game(string id, int pays, string start, string end) => new()
        {
            ["id"] = id, ["title"] = id, ["description"] = "x", ["productSlug"] = $"{id}/home",
            ["keyImages"] = new JArray(new JObject { ["type"] = "OfferImageWide", ["url"] = "https://img/x.png" }),
            ["promotions"] = new JObject { ["promotionalOffers"] = new JArray(new JObject { ["promotionalOffers"] = new JArray(new JObject {
                ["startDate"] = start, ["endDate"] = end, ["discountSetting"] = new JObject { ["discountPercentage"] = pays } }) }) }
        };
        var elements = new JArray(
            Game("gratis", 0, "2026-01-01T16:00:00.000Z", "2026-01-08T16:00:00.000Z"),
            Game("rebajado", 50, "2026-01-01T16:00:00.000Z", "2026-01-08T16:00:00.000Z"),
            Game("pasado", 0, "2025-01-01T16:00:00.000Z", "2025-01-08T16:00:00.000Z"),
            new JObject { ["id"] = "normal", ["title"] = "normal", ["promotions"] = null });
        var response = JObject.Parse(new JObject { ["data"] = new JObject { ["Catalog"] = new JObject { ["searchStore"] = new JObject { ["elements"] = elements } } } }.ToString());

        var game = Assert.Single(FreeGamesFeature.Parse(response, new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero)));
        Assert.Equal(("gratis", "https://store.epicgames.com/es-ES/p/gratis"), (game.Id, game.Url));
        Assert.Equal(new DateTimeOffset(2026, 1, 8, 16, 0, 0, TimeSpan.Zero), game.EndsAt);
    }

    [Fact]
    public void Los_rezos_avisan_a_su_hora_local()
    {
        var day = PrayerTimesFeature.Parse(JObject.Parse("""
            {"data":{"timings":{"Fajr":"06:50 (CET)","Dhuhr":"13:20","Asr":"15:40","Maghrib":"18:00","Isha":"19:30"},"meta":{"timezone":"Europe/Madrid"}}}
            """));
        var date = new DateOnly(2026, 1, 10);
        DateTimeOffset Utc(int h, int m) => new(2026, 1, 10, h, m, 0, TimeSpan.Zero);
        Assert.False(PrayerTimesFeature.IsDue(day, "Fajr", date, Utc(5, 49)));
        Assert.True(PrayerTimesFeature.IsDue(day, "Fajr", date, Utc(5, 51)));
        Assert.False(PrayerTimesFeature.IsDue(day, "Fajr", date, Utc(5, 56)));
        Assert.Throws<FormatException>(() => PrayerTimesFeature.Parse(new JObject()));
    }

    [Theory]
    [InlineData(29, 2, "2027-02-28", true)]
    [InlineData(29, 2, "2028-02-28", false)]
    [InlineData(29, 2, "2028-02-29", true)]
    [InlineData(5, 6, "2027-06-05", true)]
    public void Los_nacidos_en_bisiesto_tambien_cumplen(int day, int month, string date, bool expected) =>
        Assert.Equal(expected, BirthdaysFeature.IsToday(day, month, DateTime.Parse(date)));
}
