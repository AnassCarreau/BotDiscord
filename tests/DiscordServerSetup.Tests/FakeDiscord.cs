using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Discord.Net.Rest;
using Discord.Net.WebSockets;
using Discord.WebSocket;
using Newtonsoft.Json.Linq;

namespace DiscordServerSetup.Tests;

/// <summary>
/// Discord en memoria: API REST y gateway. Rechaza lo que Discord rechaza (límites, jerarquía de roles,
/// canales que exigen Comunidad...) y emite los eventos que provoca cada cambio. Cualquier ruta que no
/// conozca queda anotada en <see cref="Unexpected"/> para que la prueba falle.
/// </summary>
public sealed partial class FakeDiscord
{
    public const ulong BotId = 900000000000000001;
    public const ulong OwnerId = 100000000000000001;
    private const long Administrator = 8;

    private readonly object _gate = new();
    private long _sequence;
    private int _increment;
    private FakeSocket? _socket;

    public Dictionary<ulong, JObject> Guilds { get; } = new();
    public Dictionary<ulong, JObject> Users { get; } = new();
    public Dictionary<ulong, List<JObject>> Messages { get; } = new();
    public JArray Commands { get; private set; } = [];
    public long ApplicationFlags { get; private set; }
    public List<string> Unexpected { get; } = [];
    public List<string> Requests { get; } = [];
    public List<string> Rejections { get; } = [];

    /// <summary>Rechazos que delatan un error. Preguntar por un miembro que no está (404) es normal.</summary>
    public List<string> Failures => Snapshot(() => Rejections.Where(r => !(r.StartsWith("GET guilds/") && r.Contains("/members/"))).ToList());
    public Dictionary<string, JObject> InteractionResponses { get; } = new();
    public Dictionary<string, List<JObject>> Followups { get; } = new();
    public Dictionary<ulong, string> Files { get; } = new();
    public List<(ulong Message, string Emoji)> Reactions { get; } = [];

    /// <summary>Permite forzar un fallo: recibe método y ruta y devuelve el código HTTP, o null.</summary>
    public Func<string, string, int?>? Fail { get; set; }

    public FakeDiscord()
    {
        AddUser(BotId, "MiBot", bot: true);
        AddUser(OwnerId, "jefe");
    }

    // ---------------------------------------------------------------- preparación

    public ulong NewId(DateTimeOffset? at = null) =>
        ((ulong)((at ?? DateTimeOffset.UtcNow).ToUnixTimeMilliseconds() - 1420070400000) << 22) | (uint)(Interlocked.Increment(ref _increment) & 0x3FFFFF);

    public JObject AddUser(ulong id, string name, bool bot = false, bool verified = false)
    {
        var user = new JObject
        {
            ["id"] = id.ToString(), ["username"] = name, ["discriminator"] = "0", ["global_name"] = null, ["avatar"] = null,
            ["bot"] = bot, ["public_flags"] = verified ? 1 << 16 : 0
        };
        return Users[id] = user;
    }

    /// <summary>Servidor recién creado, con los mismos canales que pone Discord.</summary>
    public ulong AddGuild(string name = "Servidor de prueba", bool botIsAdmin = true, int extraChannels = 0)
    {
        var id = NewId();
        var botRole = NewId();
        var guild = new JObject
        {
            ["id"] = id.ToString(), ["name"] = name, ["icon"] = null, ["splash"] = null, ["discovery_splash"] = null,
            ["owner_id"] = OwnerId.ToString(), ["afk_channel_id"] = null, ["afk_timeout"] = 300, ["verification_level"] = 0,
            ["default_message_notifications"] = 0, ["explicit_content_filter"] = 0, ["mfa_level"] = 0, ["application_id"] = null,
            ["system_channel_id"] = null, ["system_channel_flags"] = 0, ["rules_channel_id"] = null, ["public_updates_channel_id"] = null,
            ["premium_tier"] = 0, ["premium_subscription_count"] = 0, ["preferred_locale"] = "en-US", ["nsfw_level"] = 0,
            ["features"] = new JArray(), ["emojis"] = new JArray(), ["stickers"] = new JArray(), ["premium_progress_bar_enabled"] = false,
            ["roles"] = new JArray(
                Role(id, "@everyone", 0, 0, false, 104324673),
                Role(botRole, "MiBot", 1, 0, false, botIsAdmin ? Administrator : 0, managedBy: BotId)),
            ["channels"] = new JArray(), ["members"] = new JArray(), ["voice_states"] = new JArray(), ["threads"] = new JArray(),
            ["presences"] = new JArray(), ["stage_instances"] = new JArray(), ["guild_scheduled_events"] = new JArray(), ["soundboard_sounds"] = new JArray(),
            ["automod"] = new JArray(), ["templates"] = new JArray(), ["joined_at"] = DateTimeOffset.UtcNow.ToString("O"), ["large"] = false, ["unavailable"] = false
        };
        Guilds[id] = guild;
        AddMember(id, OwnerId);
        AddMember(id, BotId, botRole);
        var text = AddChannel(id, 4, "Text Channels");
        var voice = AddChannel(id, 4, "Voice Channels");
        var general = AddChannel(id, 0, "general", text);
        AddChannel(id, 2, "General", voice);
        for (var i = 0; i < extraChannels; i++) AddChannel(id, 0, $"mi-canal-{i}", text);
        guild["system_channel_id"] = general.ToString();
        return id;
    }

    public ulong AddChannel(ulong guildId, int type, string name, ulong? parent = null)
    {
        var id = NewId();
        ((JArray)Guilds[guildId]["channels"]!).Add(new JObject
        {
            ["id"] = id.ToString(), ["type"] = type, ["name"] = name, ["position"] = 0, ["parent_id"] = parent?.ToString(),
            ["guild_id"] = guildId.ToString(), ["permission_overwrites"] = new JArray(), ["topic"] = null, ["nsfw"] = false,
            ["rate_limit_per_user"] = 0, ["bitrate"] = 64000, ["user_limit"] = 0, ["flags"] = 0
        });
        Messages[id] = [];
        return id;
    }

    public JObject AddMember(ulong guildId, ulong userId, params ulong[] roles)
    {
        var member = new JObject
        {
            ["user"] = Users[userId], ["nick"] = null, ["avatar"] = null, ["roles"] = new JArray(roles.Select(r => r.ToString())),
            ["joined_at"] = DateTimeOffset.UtcNow.ToString("O"), ["premium_since"] = null, ["deaf"] = false, ["mute"] = false, ["pending"] = false, ["flags"] = 0
        };
        ((JArray)Guilds[guildId]["members"]!).Add(member);
        Guilds[guildId]["member_count"] = ((JArray)Guilds[guildId]["members"]!).Count;
        return member;
    }

    private static JObject Role(ulong id, string name, int position, int color, bool hoist, long permissions, bool mentionable = false, ulong? managedBy = null)
    {
        var role = new JObject
        {
            ["id"] = id.ToString(), ["name"] = name, ["color"] = color,
            ["colors"] = new JObject { ["primary_color"] = color, ["secondary_color"] = null, ["tertiary_color"] = null },
            ["hoist"] = hoist, ["position"] = position, ["permissions"] = permissions.ToString(), ["managed"] = managedBy != null,
            ["mentionable"] = mentionable, ["flags"] = 0
        };
        if (managedBy != null) role["tags"] = new JObject { ["bot_id"] = managedBy.ToString() };
        return role;
    }

    // ---------------------------------------------------------------- consultas para las pruebas

    public IEnumerable<JObject> Channels(ulong guild) => Snapshot(() => Guilds[guild]["channels"]!.Cast<JObject>().ToList());
    public IEnumerable<JObject> Roles(ulong guild) => Snapshot(() => Guilds[guild]["roles"]!.Cast<JObject>().ToList());
    public JObject? Channel(ulong guild, string name) => Channels(guild).FirstOrDefault(c => (string)c["name"]! == name);
    public ulong ChannelId(ulong guild, string name) => (ulong)(Channel(guild, name) ?? throw new InvalidOperationException($"No existe el canal {name}"))["id"]!;
    public ulong RoleId(ulong guild, string name) => (ulong)Roles(guild).Single(r => (string)r["name"]! == name)["id"]!;
    public List<JObject> MessagesIn(ulong guild, string channel) => Snapshot(() => Messages[ChannelId(guild, channel)].ToList());
    public JObject? Member(ulong guild, ulong user) => Snapshot(() => Guilds[guild]["members"]!.Cast<JObject>().FirstOrDefault(m => (ulong)m["user"]!["id"]! == user));
    public List<string> RolesOf(ulong guild, ulong user) => Snapshot(() => Member(guild, user)!["roles"]!
        .Select(r => (string)Roles(guild).Single(x => (string)x["id"]! == (string)r!)["name"]!).ToList());

    public T Snapshot<T>(Func<T> read) { lock (_gate) return read(); }

    /// <summary>Permisos efectivos de un conjunto de roles en un canal, con el algoritmo que documenta Discord.</summary>
    public ulong Effective(ulong guild, string channel, params string[] roleNames)
    {
        var roles = Roles(guild).ToList();
        var mine = roles.Where(r => (int)r["position"]! == 0 || roleNames.Contains((string)r["name"]!)).ToList();
        var permissions = mine.Aggregate(0UL, (p, r) => p | ulong.Parse((string)r["permissions"]!));
        if ((permissions & Administrator) != 0) return ulong.MaxValue;
        var overwrites = Channel(guild, channel)!["permission_overwrites"]!.Cast<JObject>().ToDictionary(o => (string)o["id"]!);
        if (overwrites.TryGetValue(guild.ToString(), out var everyone))
            permissions = (permissions & ~ulong.Parse((string)everyone["deny"]!)) | ulong.Parse((string)everyone["allow"]!);
        ulong allow = 0, deny = 0;
        foreach (var role in mine.Where(r => (int)r["position"]! != 0))
            if (overwrites.TryGetValue((string)role["id"]!, out var o))
            {
                allow |= ulong.Parse((string)o["allow"]!);
                deny |= ulong.Parse((string)o["deny"]!);
            }
        return (permissions & ~deny) | allow;
    }

    // ---------------------------------------------------------------- gateway

    /// <summary>Con muchos miembros, el servidor llega solo con el bot y el resto se pide aparte y tarda.</summary>
    public bool LargeGuilds { get; set; }

    private JToken GuildCreate(JObject guild) => Snapshot(() =>
    {
        var copy = (JObject)guild.DeepClone();
        if (LargeGuilds) copy["members"] = new JArray(copy["members"]!.Where(m => (ulong)m["user"]!["id"]! == BotId));
        copy["large"] = LargeGuilds;
        return copy;
    });

    private async Task SendMembersAsync(ulong id)
    {
        if (LargeGuilds) await Task.Delay(700);
        Dispatch("GUILD_MEMBERS_CHUNK", new JObject
        {
            ["guild_id"] = id.ToString(), ["members"] = Snapshot(() => Guilds[id]["members"]!.DeepClone()), ["chunk_index"] = 0, ["chunk_count"] = 1
        });
    }

    public void Configure(DiscordSocketConfig config)
    {
        config.RestClientProvider = _ => new FakeRest(this);
        config.WebSocketProvider = () => _socket = new FakeSocket(this);
        config.UseInteractionSnowflakeDate = false;
    }

    public HttpMessageHandler HttpHandler => new FakeHttp(this);

    public void Dispatch(string type, JToken data) => _socket?.Send(new JObject { ["op"] = 0, ["t"] = type, ["s"] = Interlocked.Increment(ref _sequence), ["d"] = data.DeepClone() });

    private static JObject With(JObject source, params (string Key, JToken? Value)[] extra)
    {
        var copy = (JObject)source.DeepClone();
        foreach (var (key, value) in extra) copy[key] = value;
        return copy;
    }

    internal void OnGatewayMessage(JObject message)
    {
        switch ((int)message["op"]!)
        {
            case 1: _socket!.Send(new JObject { ["op"] = 11 }); break;
            case 2:
                Dispatch("READY", new JObject
                {
                    ["v"] = 10, ["user"] = Users[BotId], ["session_id"] = "sesion", ["resume_gateway_url"] = "wss://fake",
                    ["guilds"] = new JArray(Guilds.Keys.Select(g => new JObject { ["id"] = g.ToString(), ["unavailable"] = true })),
                    ["application"] = new JObject { ["id"] = BotId.ToString(), ["flags"] = ApplicationFlags }, ["private_channels"] = new JArray(), ["relationships"] = new JArray()
                });
                foreach (var guild in Guilds.Values.ToList()) Dispatch("GUILD_CREATE", GuildCreate(guild));
                break;
            case 8:
                foreach (var id in message["d"]!["guild_id"] is JArray many ? many.Select(x => (ulong)x) : [(ulong)message["d"]!["guild_id"]!])
                    _ = SendMembersAsync(id);
                break;
        }
    }

    // ---------------------------------------------------------------- acciones de usuarios

    /// <summary>El bot es invitado a un servidor mientras está en marcha.</summary>
    public void InviteBot(ulong guild)
    {
        var data = Snapshot(() => (JObject)Guilds[guild].DeepClone());
        data.Remove("unavailable");
        Dispatch("GUILD_CREATE", data);
    }

    public ulong Join(ulong guild, string name, bool bot = false, int accountAgeDays = 400, ulong? id = null, ulong? managedRole = null)
    {
        var userId = id ?? NewId(DateTimeOffset.UtcNow.AddDays(-accountAgeDays));
        JObject member;
        lock (_gate)
        {
            if (!Users.ContainsKey(userId)) AddUser(userId, name, bot);
            member = managedRole is { } role ? AddMember(guild, userId, role) : AddMember(guild, userId);
        }
        Dispatch("GUILD_MEMBER_ADD", With(member, ("guild_id", guild.ToString())));
        return userId;
    }

    public ulong AddManagedRole(ulong guild, string name, ulong bot)
    {
        var id = NewId();
        lock (_gate) InsertRole(guild, Role(id, name, 1, 0, false, 0, managedBy: bot));
        return id;
    }

    public ulong Say(ulong guild, string channel, ulong user, string content)
    {
        JObject message;
        lock (_gate)
        {
            message = NewMessage(ChannelId(guild, channel), Users[user], new JObject { ["content"] = content });
            Messages[ChannelId(guild, channel)].Add(message);
        }
        Dispatch("MESSAGE_CREATE", With(message, ("guild_id", guild.ToString()), ("member", MemberWithoutUser(guild, user))));
        return (ulong)message["id"]!;
    }

    /// <summary>Publicación nueva en un foro. El primer mensaje comparte ID con el hilo.</summary>
    public ulong Post(ulong guild, string forum, ulong user, string title, string content)
    {
        JObject thread;
        lock (_gate)
        {
            var id = NewId();
            thread = new JObject
            {
                ["id"] = id.ToString(), ["type"] = 11, ["name"] = title, ["guild_id"] = guild.ToString(), ["parent_id"] = ChannelId(guild, forum).ToString(),
                ["owner_id"] = user.ToString(), ["message_count"] = 0, ["member_count"] = 1, ["rate_limit_per_user"] = 0, ["flags"] = 0, ["applied_tags"] = new JArray(),
                ["thread_metadata"] = new JObject { ["archived"] = false, ["auto_archive_duration"] = 1440, ["archive_timestamp"] = DateTimeOffset.UtcNow.ToString("O"), ["locked"] = false, ["create_timestamp"] = DateTimeOffset.UtcNow.ToString("O") }
            };
            ((JArray)Guilds[guild]["threads"]!).Add(thread);
            var message = NewMessage(id, Users[user], new JObject { ["content"] = content });
            message["id"] = id.ToString();
            Messages[id] = [message];
        }
        Dispatch("THREAD_CREATE", With(thread, ("newly_created", true)));
        return (ulong)thread["id"]!;
    }

    public void MoveVoice(ulong guild, ulong user, ulong? channel)
    {
        JObject state;
        lock (_gate)
        {
            var states = (JArray)Guilds[guild]["voice_states"]!;
            states.FirstOrDefault(s => (ulong)s["user_id"]! == user)?.Remove();
            state = new JObject
            {
                ["guild_id"] = guild.ToString(), ["channel_id"] = channel?.ToString(), ["user_id"] = user.ToString(), ["session_id"] = "voz",
                ["deaf"] = false, ["mute"] = false, ["self_deaf"] = false, ["self_mute"] = false, ["self_video"] = false, ["suppress"] = false,
                ["request_to_speak_timestamp"] = null
            };
            if (channel != null) states.Add(state.DeepClone());
        }
        Dispatch("VOICE_STATE_UPDATE", With(state, ("member", Member(guild, user)!.DeepClone())));
    }

    private JObject MemberWithoutUser(ulong guild, ulong user)
    {
        var copy = (JObject)Member(guild, user)!.DeepClone();
        copy.Remove("user");
        return copy;
    }

    private ulong BasePermissions(ulong guild, ulong user)
    {
        if ((ulong)Guilds[guild]["owner_id"]! == user) return ulong.MaxValue >> 11;
        var mine = Member(guild, user)!["roles"]!.Select(r => (string)r!).ToHashSet();
        var value = Roles(guild).Where(r => (int)r["position"]! == 0 || mine.Contains((string)r["id"]!)).Aggregate(0UL, (p, r) => p | ulong.Parse((string)r["permissions"]!));
        return (value & Administrator) != 0 ? ulong.MaxValue >> 11 : value;
    }

    private string Interact(ulong guild, ulong channel, ulong user, int type, JObject data, JObject? message = null)
    {
        var id = NewId();
        var token = $"token-{id}";
        var channelJson = Channels(guild).First(c => (ulong)c["id"]! == channel);
        var interaction = new JObject
        {
            ["id"] = id.ToString(), ["application_id"] = BotId.ToString(), ["type"] = type, ["data"] = data, ["guild_id"] = guild.ToString(),
            ["channel_id"] = channel.ToString(), ["channel"] = channelJson.DeepClone(), ["token"] = token, ["version"] = 1,
            ["member"] = With(Member(guild, user)!, ("permissions", BasePermissions(guild, user).ToString())),
            ["locale"] = "es-ES", ["guild_locale"] = "es-ES", ["app_permissions"] = "8", ["entitlements"] = new JArray(),
            ["authorizing_integration_owners"] = new JObject { ["0"] = guild.ToString() }, ["context"] = 0, ["attachment_size_limit"] = 10485760
        };
        if (message != null) interaction["message"] = message.DeepClone();
        Dispatch("INTERACTION_CREATE", interaction);
        return token;
    }

    public string Click(ulong guild, ulong user, JObject message, string customId, params string[] values)
    {
        var component = Components(message).FirstOrDefault(c => (string?)c["custom_id"] == customId)
                        ?? throw new InvalidOperationException($"El mensaje no tiene '{customId}': {string.Join(", ", Components(message).Select(c => c["custom_id"]))}");
        var data = new JObject { ["custom_id"] = customId, ["component_type"] = component["type"] };
        if ((int)component["type"]! == 3) data["values"] = new JArray(values);
        return Interact(guild, (ulong)message["channel_id"]!, user, 3, data, message);
    }

    public static IEnumerable<JObject> Components(JObject message) =>
        message["components"]?.SelectMany(r => r["components"]?.Cast<JObject>() ?? []) ?? [];

    public string SubmitModal(ulong guild, ulong channel, ulong user, string customId, string field, string value) =>
        Interact(guild, channel, user, 5, new JObject
        {
            ["custom_id"] = customId,
            ["components"] = new JArray(new JObject { ["type"] = 1, ["components"] = new JArray(new JObject { ["type"] = 4, ["custom_id"] = field, ["value"] = value }) })
        });

    /// <summary>Usa un comando ("ranking") o subcomando ("sorteo crear") registrado, con sus opciones.</summary>
    public string Slash(ulong guild, string channel, ulong user, string command, params (string Name, object Value)[] options)
    {
        var path = command.Split(' ');
        var root = Commands.Cast<JObject>().SingleOrDefault(c => (string)c["name"]! == path[0]) ?? throw new InvalidOperationException($"/{path[0]} no está registrado");
        var definition = path.Skip(1).Aggregate(root, (node, name) => node["options"]!.Cast<JObject>().Single(o => (string)o["name"]! == name));
        var resolved = new JObject { ["users"] = new JObject(), ["members"] = new JObject() };
        var values = new JArray();
        foreach (var (name, value) in options)
        {
            var type = (int)definition["options"]!.Single(o => (string)o["name"]! == name)["type"]!;
            values.Add(new JObject { ["name"] = name, ["type"] = type, ["value"] = type == 6 ? value.ToString() : JToken.FromObject(value) });
            if (type != 6) continue;
            resolved["users"]![value.ToString()!] = Users[(ulong)value].DeepClone();
            resolved["members"]![value.ToString()!] = With(MemberWithoutUser(guild, (ulong)value), ("permissions", BasePermissions(guild, (ulong)value).ToString()));
        }
        foreach (var required in definition["options"]?.Where(o => (bool?)o["required"] == true) ?? [])
            if (options.All(o => o.Name != (string)required["name"]!)) throw new InvalidOperationException($"Falta la opción {required["name"]}");

        foreach (var name in path.Skip(1).Reverse())
            values = new JArray(new JObject { ["name"] = name, ["type"] = 1, ["options"] = values });
        return Interact(guild, ChannelId(guild, channel), user, 2, new JObject
        {
            ["id"] = root["id"], ["name"] = path[0], ["type"] = 1, ["options"] = values, ["resolved"] = resolved
        });
    }

    /// <summary>Mensaje privado con el que el bot respondió, listo para pulsar sus botones.</summary>
    public JObject Ephemeral(string token, ulong channel)
    {
        lock (_gate)
        {
            var data = InteractionResponses[token]["data"]!;
            return NewMessage(channel, Users[BotId], new JObject { ["content"] = data["content"], ["embeds"] = data["embeds"], ["components"] = data["components"] });
        }
    }

    /// <summary>Todo lo que el usuario acabó viendo como respuesta a su interacción.</summary>
    public string Seen(string token)
    {
        lock (_gate)
        {
            var parts = new List<JToken?>();
            if (InteractionResponses.TryGetValue(token, out var response)) parts.Add(response["data"]);
            if (Followups.TryGetValue(token, out var more)) parts.AddRange(more);
            return string.Join('\n', parts.OfType<JObject>().Select(TextOf));
        }
    }

    public static string TextOf(JObject message) => string.Join('\n', new[] { (string?)message["content"] }
        .Concat(message["embeds"]?.SelectMany(e => new[] { (string?)e["title"], (string?)e["description"] }
            .Concat(e["fields"]?.Select(f => $"{f["name"]}: {f["value"]}") ?? [])) ?? [])
        .Where(s => !string.IsNullOrEmpty(s)));
}

/// <summary>Cliente REST que consulta al Discord simulado en lugar de salir a la red.</summary>
internal sealed class FakeRest(FakeDiscord discord) : IRestClient
{
    public void SetHeader(string key, string value) { }
    public void SetCancelToken(CancellationToken cancelToken) { }
    public void Dispose() { }

    public Task<RestResponse> SendAsync(string method, string endpoint, CancellationToken cancelToken, bool headerOnly = false, string? reason = null,
        IEnumerable<KeyValuePair<string, IEnumerable<string>>>? requestHeaders = null) => Respond(method, endpoint, null);

    public Task<RestResponse> SendAsync(string method, string endpoint, string json, CancellationToken cancelToken, bool headerOnly = false, string? reason = null,
        IEnumerable<KeyValuePair<string, IEnumerable<string>>>? requestHeaders = null) => Respond(method, endpoint, JToken.Parse(json));

    public Task<RestResponse> SendAsync(string method, string endpoint, IReadOnlyDictionary<string, object> multipartParams, CancellationToken cancelToken,
        bool headerOnly = false, string? reason = null, IEnumerable<KeyValuePair<string, IEnumerable<string>>>? requestHeaders = null)
    {
        var body = multipartParams.TryGetValue("payload_json", out var payload) ? (JObject)JToken.Parse(payload.ToString()!) : new JObject();
        // MultipartFile es interno en Discord.Net: se lee por reflexión.
        foreach (var file in multipartParams.Values.Where(v => v.GetType().Name == "MultipartFile"))
        {
            using var reader = new StreamReader((Stream)file.GetType().GetProperty("Stream")!.GetValue(file)!, Encoding.UTF8, leaveOpen: true);
            body["$file"] = reader.ReadToEnd();
        }
        return Respond(method, endpoint, body);
    }

    private async Task<RestResponse> Respond(string method, string endpoint, JToken? body)
    {
        await Task.Yield();
        var (status, result) = discord.Handle(method, endpoint, body);
        var stream = new MemoryStream(Encoding.UTF8.GetBytes(result?.ToString() ?? ""));
        return new RestResponse((HttpStatusCode)status, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), stream);
    }
}

internal sealed class FakeHttp(FakeDiscord discord) : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content == null ? null : JToken.Parse(await request.Content.ReadAsStringAsync(ct));
        var (status, result) = discord.Handle(request.Method.Method, request.RequestUri!.PathAndQuery["/api/v10/".Length..], body);
        return new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(result?.ToString() ?? "") };
    }
}

internal sealed class FakeSocket(FakeDiscord discord) : IWebSocketClient
{
    private readonly System.Threading.Channels.Channel<JObject> _outgoing = System.Threading.Channels.Channel.CreateUnbounded<JObject>();
    private readonly CancellationTokenSource _closed = new();

    public event Func<byte[], int, int, Task>? BinaryMessage { add { } remove { } }
    public event Func<string, Task>? TextMessage;
    public event Func<Exception, Task>? Closed { add { } remove { } }

    public void SetHeader(string key, string value) { }
    public void SetCancelToken(CancellationToken cancelToken) { }
    public void Dispose() { }

    public Task ConnectAsync(string host)
    {
        _ = Task.Run(async () =>
        {
            await foreach (var message in _outgoing.Reader.ReadAllAsync(_closed.Token))
                if (TextMessage is { } handler) await handler(message.ToString());
        });
        Send(new JObject { ["op"] = 10, ["d"] = new JObject { ["heartbeat_interval"] = 45000 } });
        return Task.CompletedTask;
    }

    public Task DisconnectAsync(int closeCode = 1000) { _closed.Cancel(); return Task.CompletedTask; }

    public Task SendAsync(byte[] data, int index, int count, bool isText)
    {
        discord.OnGatewayMessage(JObject.Parse(Encoding.UTF8.GetString(data, index, count)));
        return Task.CompletedTask;
    }

    public void Send(JObject message) => _outgoing.Writer.TryWrite(message);
}
