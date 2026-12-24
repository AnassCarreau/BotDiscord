using DiscordServerSetup.Models;
using DiscordServerSetup.Services;
using DiscordServerSetup.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace DiscordServerSetup.Tests;

/// <summary>Arranca el bot real contra el Discord simulado.</summary>
public sealed class BotFixture : IAsyncDisposable
{
    public static readonly string Root = FindRoot();
    public static readonly TemplateStore Templates = new(Root);

    private readonly string _database = Path.Combine(Path.GetTempPath(), $"bot-{Guid.NewGuid():N}.db");
    private BotHost? _host;

    public FakeDiscord Discord { get; } = new();
    public AppConfig Config { get; }
    public BotHost Host => _host ?? throw new InvalidOperationException("El bot no está en marcha");
    public Database Db => Host.Services.GetRequiredService<Database>();
    public T Get<T>() where T : notnull => Host.Services.GetRequiredService<T>();

    public BotFixture(string template = "barrio")
    {
        Config = new AppConfig { Token = "MTIz.abc.def", Template = template };
        Config.Settings.DatabasePath = _database;
        // Los 15 bots del catálogo existen y están verificados en el Discord simulado.
        foreach (var bot in Templates.Bots.Values) Discord.AddUser(bot.ClientId, bot.Name, bot: true, verified: true);
    }

    public async Task StartAsync()
    {
        _host = new BotHost(Config, Templates, Discord.Configure, Discord.HttpHandler, new OfflineFeeds());
        await _host.StartAsync();
    }

    public async Task StopAsync()
    {
        if (_host != null) await _host.DisposeAsync();
        _host = null;
    }

    public async Task WaitReadyAsync(ulong guild) =>
        await Until(() => Db.GetGuild(guild) is { State: GuildState.Ready } && Host.Client.GetGuild(guild) != null, "el servidor esté montado");

    /// <summary>Servidor nuevo ya montado y con el bot en marcha.</summary>
    public async Task<ulong> StartWithGuildAsync()
    {
        var guild = Discord.AddGuild();
        await StartAsync();
        await WaitReadyAsync(guild);
        await Until(() => Discord.Commands.Count > 0, "se registren los comandos");
        return guild;
    }

    public ulong JoinVerified(ulong guild, string name, string role)
    {
        var user = Discord.Join(guild, name);
        Discord.Handle("PUT", $"guilds/{guild}/members/{user}/roles/{Discord.RoleId(guild, role)}", null);
        return user;
    }

    public async Task<string> ReplyAsync(string token)
    {
        await Until(() => Discord.Seen(token).Length > 0, $"haya respuesta a {token}");
        return Discord.Seen(token);
    }

    public static async Task Until(Func<bool> condition, string what, int seconds = 20)
    {
        var limit = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > limit) throw new TimeoutException($"Se agotó el tiempo esperando a que {what}");
            await Task.Delay(20);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { "", "-wal", "-shm" }) File.Delete(_database + suffix);
    }

    private static string FindRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder != null && !File.Exists(Path.Combine(folder.FullName, "DiscordServerSetup.csproj"))) folder = folder.Parent;
        return folder?.FullName ?? throw new DirectoryNotFoundException("No se encuentra la raíz del proyecto");
    }

    /// <summary>Las API de contenidos no se consultan en las pruebas.</summary>
    private sealed class OfflineFeeds : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable) { Content = new StringContent("") });
    }
}
