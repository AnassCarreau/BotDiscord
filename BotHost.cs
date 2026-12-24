using System.Reflection;
using Discord;
using Discord.Interactions;
using Discord.Net;
using Discord.Rest;
using Discord.WebSocket;
using DiscordServerSetup.Core;
using DiscordServerSetup.Features;
using DiscordServerSetup.Models;
using DiscordServerSetup.Services;
using DiscordServerSetup.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace DiscordServerSetup;

/// <summary>Bot en marcha: conexión, montaje automático, comandos y tareas periódicas.</summary>
public sealed class BotHost : IAsyncDisposable
{
    private const ApplicationFlags LimitedIntents = ApplicationFlags.GatewayGuildMembersLimited | ApplicationFlags.GatewayMessageContentLimited;

    private readonly AppConfig _config;
    private readonly DiscordSocketClient _client;
    private readonly InteractionService _interactions;
    private readonly ServiceProvider _services;
    private readonly CancellationTokenSource _stop = new();
    private readonly TaskCompletionSource<int> _finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _ready;

    public DiscordSocketClient Client => _client;
    public IServiceProvider Services => _services;

    /// <param name="configure">Permite a las pruebas sustituir la conexión con Discord.</param>
    /// <param name="restOnly">Para los comandos de consola: cliente REST propio, sin conexión al gateway.</param>
    public BotHost(AppConfig config, TemplateStore templates, Action<DiscordSocketConfig>? configure = null,
        HttpMessageHandler? discordHttp = null, HttpMessageHandler? feedHttp = null, bool restOnly = false)
    {
        _config = config;
        var socketConfig = new DiscordSocketConfig
        {
            GatewayIntents = GatewayIntents.Guilds | GatewayIntents.GuildMembers | GatewayIntents.GuildBans |
                             GatewayIntents.GuildMessages | GatewayIntents.GuildVoiceStates | GatewayIntents.MessageContent,
            AlwaysDownloadUsers = true,
            MessageCacheSize = 200,
            DefaultRetryMode = RetryMode.AlwaysRetry,
            LogLevel = LogSeverity.Info
        };
        configure?.Invoke(socketConfig);
        _client = new DiscordSocketClient(socketConfig);
        _interactions = new InteractionService(_client, new InteractionServiceConfig { DefaultRunMode = RunMode.Async, LogLevel = LogSeverity.Warning });

        var services = new ServiceCollection()
            .AddSingleton(config).AddSingleton(templates).AddSingleton(_client).AddSingleton(restOnly ? new DiscordRestClient(socketConfig) : _client.Rest)
            .AddSingleton(_interactions)
            .AddSingleton(new Database(config.Settings.DatabasePath))
            .AddSingleton(new DiscordRawApi(DiscordRawApi.CreateClient(config.Token, discordHttp)))
            .AddSingleton(new FeedClient(feedHttp == null
                ? new HttpClient { Timeout = TimeSpan.FromSeconds(20) }
                : new HttpClient(feedHttp)))
            .AddSingleton<GuildRegistry>().AddSingleton<PanelPublisher>().AddSingleton<RoleOrganizer>()
            .AddSingleton<ServerBuilder>().AddSingleton<GuildSetup>();
        foreach (var feature in typeof(IPanelFeature).Assembly.GetTypes().Where(IsFeature))
        {
            services.AddSingleton(feature);
            foreach (var role in new[] { typeof(IPanelFeature), typeof(IEventFeature), typeof(IScheduledFeature) }.Where(i => i.IsAssignableFrom(feature)))
                services.AddSingleton(role, p => p.GetRequiredService(feature));
        }
        _services = services.BuildServiceProvider();
    }

    private static bool IsFeature(Type t) => t is { IsClass: true, IsAbstract: false } &&
        (typeof(IPanelFeature).IsAssignableFrom(t) || typeof(IEventFeature).IsAssignableFrom(t) || typeof(IScheduledFeature).IsAssignableFrom(t));

    public async Task StartAsync()
    {
        _services.GetRequiredService<Database>().CloseUnfinishedTickets();
        _client.Log += Log.FromDiscord;
        _interactions.Log += Log.FromDiscord;
        _interactions.InteractionExecuted += OnExecutedAsync;
        await _interactions.AddModulesAsync(Assembly.GetExecutingAssembly(), _services);

        _client.Ready += () => Log.Background("inicio", OnReadyAsync);
        _client.GuildAvailable += guild => Log.Background($"servidor {guild.Name}", () => _services.GetRequiredService<GuildSetup>().HandleAsync(guild, false));
        _client.JoinedGuild += guild => Log.Background($"servidor {guild.Name}", () => _services.GetRequiredService<GuildSetup>().HandleAsync(guild, true));
        _client.InteractionCreated += interaction => Log.Background("comando", () =>
            _interactions.ExecuteCommandAsync(new SocketInteractionContext(_client, interaction), _services));
        _client.Disconnected += OnDisconnectedAsync;
        foreach (var feature in _services.GetServices<IEventFeature>()) feature.Attach(_client);

        await _client.LoginAsync(TokenType.Bot, _config.Token);
        if (_config.Settings.EnableIntentsAutomatically) await EnableIntentsAsync();
        await _client.StartAsync();
    }

    /// <summary>Espera a que el bot se detenga. Devuelve el código de salida del proceso.</summary>
    public Task<int> WaitAsync() => _finished.Task;

    public void Stop(int exitCode = 0)
    {
        _stop.Cancel();
        _finished.TrySetResult(exitCode);
    }

    /// <summary>
    /// Activa en el portal los permisos "Server Members" y "Message Content". Discord permite hacerlo por API
    /// a los bots que están en menos de 100 servidores.
    /// </summary>
    private async Task EnableIntentsAsync()
    {
        var application = await _client.Rest.GetApplicationInfoAsync();
        bool Has(ApplicationFlags full, ApplicationFlags limited) => (application.Flags & (full | limited)) != 0;
        if (Has(ApplicationFlags.GatewayGuildMembers, ApplicationFlags.GatewayGuildMembersLimited) &&
            Has(ApplicationFlags.GatewayMessageContent, ApplicationFlags.GatewayMessageContentLimited)) return;

        try
        {
            var keep = application.Flags & ApplicationFlags.GatewayPresenceLimited;
            await _client.Rest.ModifyCurrentBotApplicationAsync(a => a.Flags = keep | LimitedIntents);
            Log.Ok("🔓 Permisos de gateway activados en el portal de Discord.");
        }
        catch (Exception ex)
        {
            Log.Warn($"No se pudieron activar los permisos de gateway automáticamente ({ex.Message}).");
        }
    }

    private async Task OnReadyAsync()
    {
        if (Interlocked.Exchange(ref _ready, 1) == 1) return;   // Ready se repite en cada reconexión

        Log.Ok($"✅ Conectado como {_client.CurrentUser.Username} en {_client.Guilds.Count} servidor(es).");
        Log.Info($"🔗 Enlace para añadirlo a un servidor: {InviteUrl(_client.CurrentUser.Id)}");
        if (_client.Guilds.Count == 0)
            Log.Info("   Crea un servidor vacío en Discord, abre ese enlace y elígelo: se montará solo.");

        _services.GetRequiredService<Database>().PrunePublished(TimeSpan.FromDays(90));
        foreach (var feature in _services.GetServices<IScheduledFeature>())
            _ = Task.Run(() => ScheduleAsync(feature, _stop.Token));
        await RegisterCommandsAsync();
        await _client.SetCustomStatusAsync("Usa /ayuda");
    }

    private async Task RegisterCommandsAsync()
    {
        while (true)
        {
            try
            {
                await _interactions.RegisterCommandsGloballyAsync();
                return;
            }
            catch (Exception ex) when (!_stop.IsCancellationRequested)
            {
                Log.Error("No se pudieron registrar los comandos. Reintento en un minuto", ex);
                await Task.Delay(TimeSpan.FromMinutes(1), _stop.Token);
            }
        }
    }

    /// <summary>Administrador es necesario para activar Comunidad, crear roles de staff y ver todos los canales.</summary>
    public static string InviteUrl(ulong applicationId) =>
        $"https://discord.com/oauth2/authorize?client_id={applicationId}&scope=bot+applications.commands&permissions={(ulong)GuildPermission.Administrator}";

    private static async Task ScheduleAsync(IScheduledFeature feature, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(feature.Interval);
        try
        {
            do
            {
                try { await feature.TickAsync(ct); }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    Log.Error($"Fallo en la tarea {feature.GetType().Name}", ex);
                }
            } while (await timer.WaitForNextTickAsync(ct));
        }
        catch (OperationCanceledException) { /* apagado normal */ }
    }

    private Task OnDisconnectedAsync(Exception exception)
    {
        var closed = exception as WebSocketClosedException ?? exception.InnerException as WebSocketClosedException;
        if (closed?.CloseCode == 4014)
        {
            Log.Error("Discord rechaza la conexión porque faltan permisos de gateway. Abre https://discord.com/developers/applications, " +
                      "entra en tu aplicación → Bot y activa «Server Members Intent» y «Message Content Intent».");
            Stop(3);
        }
        return Task.CompletedTask;
    }

    private static async Task OnExecutedAsync(ICommandInfo command, IInteractionContext context, IResult result)
    {
        if (result.IsSuccess) return;
        if (result is ExecuteResult { Exception: { } exception }) Log.Error($"Fallo en {command?.Name ?? "una interacción"}", exception.InnerException ?? exception);

        var text = result.Error switch
        {
            InteractionCommandError.UnmetPrecondition => result.ErrorReason,
            InteractionCommandError.UnknownCommand => "Ese botón o comando ya no está disponible.",
            InteractionCommandError.ConvertFailed or InteractionCommandError.BadArgs => "Alguno de los datos no es válido.",
            _ => "Algo ha fallado. Inténtalo de nuevo y, si continúa, avisa al equipo."
        };
        try
        {
            if (context.Interaction.HasResponded) await context.Interaction.FollowupAsync("❌ " + text, ephemeral: true);
            else await context.Interaction.RespondAsync("❌ " + text, ephemeral: true);
        }
        catch (Exception ex) { Log.Warn($"No se pudo responder a la interacción: {ex.Message}"); }
    }

    public async ValueTask DisposeAsync()
    {
        Stop();
        await _client.StopAsync();
        await _client.LogoutAsync();
        await _services.DisposeAsync();
        _stop.Dispose();
    }
}
