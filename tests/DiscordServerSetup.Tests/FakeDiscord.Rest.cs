using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace DiscordServerSetup.Tests;

public sealed partial class FakeDiscord
{
    private sealed class Rejected(int status, string message) : Exception(message) { public int Status => status; }

    private static void Require(bool ok, string message, int status = 400) { if (!ok) throw new Rejected(status, message); }

    internal (int Status, JToken? Body) Handle(string method, string path, JToken? body)
    {
        var events = new List<(string, JToken)>();
        (int, JToken?) result;
        lock (_gate)
        {
            Requests.Add($"{method} {path}");
            try
            {
                if (Fail?.Invoke(method, path) is { } forced) throw new Rejected(forced, "fallo forzado");
                var value = Route(method, path, body, events);
                result = value == null ? (204, null) : (200, value.DeepClone());
            }
            catch (Rejected r)
            {
                Rejections.Add($"{method} {path} → {r.Status} {r.Message}");
                result = (r.Status, new JObject { ["code"] = 50035, ["message"] = r.Message });
            }
        }
        foreach (var (type, data) in events) Dispatch(type, data);
        return result;
    }

    private JToken? Route(string method, string fullPath, JToken? body, List<(string, JToken)> events)
    {
        var path = fullPath.Split('?')[0];
        var p = path.Split('/');
        ulong Id(int i) => ulong.Parse(p[i]);
        var o = body as JObject;

        switch (method, p[0], p.Length)
        {
            case ("GET", "users", 2): return p[1] == "@me" ? Users[BotId] : Users.GetValueOrDefault(Id(1)) ?? throw new Rejected(404, "Unknown User");
            case ("GET", "gateway", 2):
                return new JObject
                {
                    ["url"] = "wss://fake", ["shards"] = 1,
                    ["session_start_limit"] = new JObject { ["total"] = 1000, ["remaining"] = 999, ["reset_after"] = 1, ["max_concurrency"] = 1 }
                };
            case ("GET", "oauth2", 3): return Application();
            case ("GET", "applications", 2): return Application();
            case ("PATCH", "applications", 2):
                const long limited = (1 << 13) | (1 << 15) | (1 << 19);
                Require(((long)o!["flags"]! & ~limited) == 0, "Solo se pueden cambiar los flags limitados");
                ApplicationFlags = (long)o["flags"]!;
                return Application();
            case ("PUT", "applications", 3) when p[2] == "commands": return RegisterCommands((JArray)body!);
            case ("POST", "interactions", 4): return Callback(p[2], o!, events);
            case var (_, w, _) when w == "webhooks": return Webhook(method, p, o!, events);
            case var (_, c, _) when c == "channels": return ChannelRoute(method, p, fullPath, o, events);
            case var (_, g, _) when g == "guilds": return GuildRoute(method, p, body, events);
        }
        return NotFound(method, path);
    }

    private JToken? NotFound(string method, string path)
    {
        Unexpected.Add($"{method} {path}");
        throw new Rejected(404, "Ruta no simulada");
    }

    private JObject Application() => new()
    {
        ["id"] = BotId.ToString(), ["name"] = "MiBot", ["icon"] = null, ["description"] = "", ["bot_public"] = false, ["bot_require_code_grant"] = false,
        ["verify_key"] = "x", ["flags"] = ApplicationFlags, ["owner"] = Users[OwnerId], ["rpc_origins"] = new JArray(), ["tags"] = new JArray(),
        ["redirect_uris"] = new JArray(), ["event_webhooks_status"] = 1
    };

    // ---------------------------------------------------------------- servidores

    private JToken? GuildRoute(string method, string[] p, JToken? body, List<(string, JToken)> events)
    {
        var guildId = ulong.Parse(p[1]);
        var guild = Guilds.GetValueOrDefault(guildId) ?? throw new Rejected(404, "Unknown Guild");
        var o = body as JObject;
        if (method != "GET") Require((Member(guildId, BotId)!["roles"]!.Any(r => Roles(guildId).Any(x => (string)x["id"]! == (string)r! && ((long)x["permissions"]! & Administrator) != 0))), "Missing Permissions", 403);

        switch (method, p.Length > 2 ? p[2] : "", p.Length)
        {
            case ("GET", "", 2): return With(guild, ("approximate_member_count", guild["member_count"]), ("approximate_presence_count", 1));
            case ("PATCH", "", 2): return PatchGuild(guild, o!, events);
            case ("GET", "roles", 3): return guild["roles"];
            case ("POST", "roles", 3):
                Require(((string)o!["name"]!).Length is > 0 and <= 100, "Nombre de rol no válido");
                Require(Roles(guildId).Count() < 250, "Máximo 250 roles");
                var color = (int?)o["colors"]?["primary_color"] ?? (int?)o["color"] ?? 0;
                var role = Role(NewId(), (string)o["name"]!, 1, color, (bool?)o["hoist"] ?? false, long.Parse((string?)o["permissions"] ?? "0"), (bool?)o["mentionable"] ?? false);
                InsertRole(guildId, role);
                events.Add(("GUILD_ROLE_CREATE", new JObject { ["guild_id"] = p[1], ["role"] = role.DeepClone() }));
                return role;
            case ("PATCH", "roles", 3): return MoveRoles(guildId, (JArray)body!, events);
            case ("PATCH", "roles", 4):
                var edited = Roles(guildId).First(r => (string)r["id"]! == p[3]);
                Require((int)edited["position"]! < BotTop(guildId), "Missing Permissions", 403);
                foreach (var change in o!.Properties()) edited[change.Name] = change.Value;
                if (o["colors"]?["primary_color"] is { } primary) edited["color"] = primary;
                events.Add(("GUILD_ROLE_UPDATE", new JObject { ["guild_id"] = p[1], ["role"] = edited.DeepClone() }));
                return edited;
            case ("GET", "channels", 3): return guild["channels"];
            case ("POST", "channels", 3): return CreateChannel(guildId, guild, o!, events);
            case ("PATCH", "channels", 3):
                foreach (var move in (JArray)body!)
                {
                    var moved = Channels(guildId).FirstOrDefault(c => (string)c["id"]! == (string)move["id"]!) ?? throw new Rejected(400, "Canal desconocido");
                    if (move["position"] is { Type: JTokenType.Integer } position) moved["position"] = position;
                    events.Add(("CHANNEL_UPDATE", moved.DeepClone()));
                }
                return null;
            case ("GET", "members", 4): return Member(guildId, ulong.Parse(p[3])) ?? throw new Rejected(404, "Unknown Member");
            case ("PATCH", "members", 4): return PatchMember(guildId, ulong.Parse(p[3]), o!, events);
            case ("PUT" or "DELETE", "members", 6) when p[4] == "roles":
                return ChangeMemberRole(guildId, ulong.Parse(p[3]), p[5], method == "PUT", events);
            case ("DELETE", "members", 4): RemoveMember(guildId, ulong.Parse(p[3]), events); return null;
            case ("PUT", "bans", 4): RemoveMember(guildId, ulong.Parse(p[3]), events); (guild["bans"] ??= new JArray()).Value<JArray>()!.Add(p[3]); return null;
            case ("GET", "auto-moderation", 4): return guild["automod"];
            case ("POST", "auto-moderation", 4): return CreateAutoMod(guildId, guild, o!);
            case ("PATCH", "welcome-screen", 3):
                Require(HasCommunity(guild), "La pantalla de bienvenida exige Comunidad", 403);
                var shown = (JArray)o!["welcome_channels"]!;
                Require(shown.Count <= 5, "Máximo 5 canales");
                Require(((string)o["description"]!).Length <= 140, "Descripción demasiado larga");
                foreach (var c in shown)
                {
                    Require(Channels(guildId).Any(x => (string)x["id"]! == (string)c["channel_id"]!), "Canal desconocido");
                    Require(((string)c["description"]!).Length is > 0 and <= 50, "Descripción de canal no válida");
                }
                guild["welcome_screen"] = o;
                return o;
            case ("PUT", "incident-actions", 3): guild["incidents"] = o; return new JObject { ["invites_disabled_until"] = o!["invites_disabled_until"], ["dms_disabled_until"] = null };
            case ("GET", "templates", 3): return guild["templates"];
            case ("POST", "templates", 3):
                Require(((string)o!["name"]!).Length is > 0 and <= 100 && ((string)o["description"]!).Length <= 120, "Plantilla no válida");
                var template = new JObject { ["code"] = "abc123", ["name"] = o["name"], ["syncs"] = 0 };
                ((JArray)guild["templates"]!).Add(template);
                return template;
            case ("PUT", "templates", 4):
                var synced = guild["templates"]!.First(t => (string)t["code"]! == p[3]);
                synced["syncs"] = (int)synced["syncs"]! + 1;
                return synced;
        }
        return NotFound(method, string.Join('/', p));
    }

    private static bool HasCommunity(JObject guild) => guild["features"]!.Any(f => (string)f! == "COMMUNITY");

    private JObject PatchGuild(JObject guild, JObject changes, List<(string, JToken)> events)
    {
        var id = (ulong)guild["id"]!;
        var next = With(guild, changes.Properties().Select(x => (x.Name, (JToken?)x.Value)).ToArray());
        foreach (var key in new[] { "rules_channel_id", "public_updates_channel_id", "system_channel_id", "afk_channel_id" })
            if (next[key] is { Type: JTokenType.String } channel)
                Require(Channels(id).Any(c => (string)c["id"]! == (string)channel! && (int)c["type"]! == (key == "afk_channel_id" ? 2 : 0)), $"{key} no es un canal válido");
        if (HasCommunity(next))
        {
            Require(next["rules_channel_id"]?.Type == JTokenType.String && next["public_updates_channel_id"]?.Type == JTokenType.String, "Comunidad exige canal de normas y de novedades");
            Require((int)next["verification_level"]! >= 1 && (int)next["explicit_content_filter"]! == 2, "Comunidad exige verificación y filtro de contenido");
        }
        Require((int)next["afk_timeout"]! is 60 or 300 or 900 or 1800 or 3600, "afk_timeout no válido");
        foreach (var change in changes.Properties()) guild[change.Name] = change.Value.DeepClone();
        events.Add(("GUILD_UPDATE", guild.DeepClone()));
        return guild;
    }

    private void InsertRole(ulong guild, JObject role)
    {
        // Los roles nuevos entran por abajo y empujan a los demás.
        foreach (var other in Roles(guild).Where(r => (int)r["position"]! > 0)) other["position"] = (int)other["position"]! + 1;
        ((JArray)Guilds[guild]["roles"]!).Add(role);
    }

    private int BotTop(ulong guild) => RolesOfMember(guild, BotId).Max(r => (int)r["position"]!);

    private IEnumerable<JObject> RolesOfMember(ulong guild, ulong user)
    {
        var ids = Member(guild, user)!["roles"]!.Select(r => (string)r!).ToHashSet();
        return Roles(guild).Where(r => ids.Contains((string)r["id"]!) || (int)r["position"]! == 0);
    }

    private JToken MoveRoles(ulong guild, JArray moves, List<(string, JToken)> events)
    {
        var top = BotTop(guild);
        var wanted = moves.ToDictionary(m => (string)m["id"]!, m => (int)m["position"]!);
        foreach (var role in Roles(guild).Where(r => wanted.ContainsKey((string)r["id"]!)))
            Require((int)role["position"]! < top && wanted[(string)role["id"]!] < top && (int)role["position"]! > 0, "No puedes mover un rol igual o superior al tuyo", 403);
        foreach (var role in Roles(guild).Where(r => wanted.ContainsKey((string)r["id"]!)))
        {
            role["position"] = wanted[(string)role["id"]!];
            events.Add(("GUILD_ROLE_UPDATE", new JObject { ["guild_id"] = guild.ToString(), ["role"] = role.DeepClone() }));
        }
        Require(Roles(guild).Select(r => (int)r["position"]!).Distinct().Count() == Roles(guild).Count(), "Posiciones repetidas");
        return Guilds[guild]["roles"]!;
    }

    private JToken? ChangeMemberRole(ulong guild, ulong user, string roleId, bool add, List<(string, JToken)> events)
    {
        var member = Member(guild, user) ?? throw new Rejected(404, "Unknown Member");
        var role = Roles(guild).FirstOrDefault(r => (string)r["id"]! == roleId) ?? throw new Rejected(404, "Unknown Role");
        Require((int)role["position"]! < BotTop(guild) && !(bool)role["managed"]!, "Missing Permissions", 403);
        var roles = (JArray)member["roles"]!;
        var current = roles.FirstOrDefault(r => (string)r! == roleId);
        if (add && current == null) roles.Add(roleId);
        if (!add) current?.Remove();
        events.Add(("GUILD_MEMBER_UPDATE", With(member, ("guild_id", guild.ToString()))));
        return null;
    }

    private JToken PatchMember(ulong guild, ulong user, JObject changes, List<(string, JToken)> events)
    {
        var member = Member(guild, user) ?? throw new Rejected(404, "Unknown Member");
        if (changes.TryGetValue("channel_id", out var channel))
        {
            var state = Guilds[guild]["voice_states"]!.FirstOrDefault(s => (ulong)s["user_id"]! == user) ?? throw new Rejected(400, "El usuario no está en un canal de voz");
            var target = channel.Type == JTokenType.Null ? null : (string?)channel;
            state["channel_id"] = target;
            var data = With((JObject)state, ("member", member.DeepClone()));
            if (target == null) state.Remove();
            events.Add(("VOICE_STATE_UPDATE", data));
        }
        if (changes.TryGetValue("communication_disabled_until", out var until)) member["communication_disabled_until"] = until;
        if (changes.TryGetValue("roles", out var roles))
        {
            member["roles"] = roles.DeepClone();
            events.Add(("GUILD_MEMBER_UPDATE", With(member, ("guild_id", guild.ToString()))));
        }
        return member;
    }

    private void RemoveMember(ulong guild, ulong user, List<(string, JToken)> events)
    {
        (Member(guild, user) ?? throw new Rejected(404, "Unknown Member")).Remove();
        events.Add(("GUILD_MEMBER_REMOVE", new JObject { ["guild_id"] = guild.ToString(), ["user"] = Users[user].DeepClone() }));
    }

    private JToken CreateAutoMod(ulong guildId, JObject guild, JObject rule)
    {
        var rules = (JArray)guild["automod"]!;
        var type = (int)rule["trigger_type"]!;
        Require(rules.Count(r => (int)r["trigger_type"]! == type) < (type == 1 ? 6 : 1), "Demasiadas reglas de ese tipo");
        foreach (var pattern in rule["trigger_metadata"]?["regex_patterns"] ?? new JArray())
            Require(((string)pattern!).Length <= 260, "Expresión demasiado larga");
        foreach (var action in rule["actions"]!)
        {
            if ((int)action["type"]! == 2) Require(Channels(guildId).Any(c => (string)c["id"]! == (string)action["metadata"]!["channel_id"]!), "Canal de avisos desconocido");
            if ((int)action["type"]! == 3) Require(type is 1 or 5, "El silencio solo vale para palabras y menciones");
            Require(((string?)action["metadata"]?["custom_message"])?.Length is null or <= 150, "Mensaje demasiado largo");
        }
        foreach (var role in rule["exempt_roles"] ?? new JArray()) Require(Roles(guildId).Any(r => (string)r["id"]! == role.ToString()), "Rol exento desconocido");
        var created = With(rule, ("id", NewId().ToString()), ("guild_id", guildId.ToString()), ("creator_id", BotId.ToString()));
        created["trigger_metadata"] ??= new JObject();
        created["exempt_roles"] ??= new JArray();
        created["exempt_channels"] ??= new JArray();
        rules.Add(created);
        return created;
    }

    // ---------------------------------------------------------------- canales y mensajes

    private JObject CreateChannel(ulong guildId, JObject guild, JObject o, List<(string, JToken)> events)
    {
        var type = (int)o["type"]!;
        var name = (string)o["name"]!;
        Require(name.Length is > 0 and <= 100, "Nombre de canal no válido");
        Require(((string?)o["topic"])?.Length is null or <= 1024, "Tema demasiado largo");
        if (type is 5 or 13 or 15) Require(HasCommunity(guild), "Este tipo de canal exige Comunidad");
        if (type is 0 or 5 or 15) name = Spaces().Replace(name.ToLowerInvariant(), "-");
        if (type == 2 && o["bitrate"] is { Type: JTokenType.Integer } bitrate) Require((int)bitrate is >= 8000 and <= 96000, "Bitrate no válido");
        if (o["parent_id"] is { Type: not JTokenType.Null } parent)
        {
            Require(Channels(guildId).Any(c => (string)c["id"]! == parent.ToString() && (int)c["type"]! == 4), "La categoría no existe");
            Require(Channels(guildId).Count(c => c["parent_id"]?.ToString() == parent.ToString()) < 50, "Categoría llena");
        }
        CheckOverwrites(guildId, o["permission_overwrites"] as JArray);
        Require(o["flags"] == null, "Los flags solo se aceptan al modificar el canal");
        var tags = o["available_tags"] as JArray ?? [];
        Require(tags.Count <= 20, "Máximo 20 etiquetas");
        foreach (var tag in tags)
        {
            Require(((string)tag["name"]!).Length is > 0 and <= 20, "Etiqueta no válida");
            tag["id"] = NewId().ToString();
        }

        var id = NewId();
        var channel = new JObject
        {
            ["id"] = id.ToString(), ["type"] = type, ["name"] = name, ["position"] = o["position"] is { Type: JTokenType.Integer } x ? x : 0,
            ["parent_id"] = o["parent_id"]?.Type is null or JTokenType.Null ? null : o["parent_id"]!.ToString(), ["guild_id"] = guildId.ToString(),
            ["permission_overwrites"] = o["permission_overwrites"] ?? new JArray(), ["topic"] = o["topic"], ["nsfw"] = o["nsfw"] ?? false,
            ["rate_limit_per_user"] = o["rate_limit_per_user"] ?? 0, ["bitrate"] = o["bitrate"] ?? 64000, ["user_limit"] = o["user_limit"] ?? 0,
            ["flags"] = o["flags"] ?? 0, ["available_tags"] = tags
        };
        ((JArray)guild["channels"]!).Add(channel);
        Messages[id] = [];
        events.Add(("CHANNEL_CREATE", channel.DeepClone()));
        return channel;
    }

    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();

    private void CheckOverwrites(ulong guild, JArray? overwrites)
    {
        foreach (var o in overwrites ?? [])
        {
            var id = o["id"]!.ToString();
            Require((int)o["type"]! == 0 ? Roles(guild).Any(r => (string)r["id"]! == id) : Member(guild, ulong.Parse(id)) != null, "Permiso para un rol o miembro desconocido");
            Require((ulong.Parse(o["allow"]!.ToString()) & ulong.Parse(o["deny"]!.ToString())) == 0, "Permite y deniega lo mismo");
        }
        Require((overwrites ?? []).Select(o => o["id"]!.ToString()).Distinct().Count() == (overwrites ?? []).Count, "Permisos repetidos");
    }

    private (ulong Guild, JObject Channel) FindChannel(ulong id)
    {
        foreach (var guild in Guilds.Keys)
            if (Channels(guild).FirstOrDefault(c => (ulong)c["id"]! == id) is { } channel) return (guild, channel);
        foreach (var guild in Guilds)
            if (guild.Value["threads"]!.FirstOrDefault(c => (ulong)c["id"]! == id) is JObject thread) return (guild.Key, thread);
        throw new Rejected(404, "Unknown Channel");
    }

    private JToken? ChannelRoute(string method, string[] p, string fullPath, JObject? o, List<(string, JToken)> events)
    {
        var id = ulong.Parse(p[1]);
        var (guildId, channel) = FindChannel(id);
        switch (method, p.Length > 2 ? p[2] : "", p.Length)
        {
            case ("GET", "", 2): return channel;
            case ("PATCH", "", 2):
                CheckOverwrites(guildId, o!["permission_overwrites"] as JArray);
                foreach (var change in o.Properties()) channel[change.Name] = change.Value;
                events.Add(("CHANNEL_UPDATE", channel.DeepClone()));
                return channel;
            case ("DELETE", "", 2):
                var guild = Guilds[guildId];
                Require(!HasCommunity(guild) || ((string?)guild["rules_channel_id"] != p[1] && (string?)guild["public_updates_channel_id"] != p[1]), "Canal obligatorio de Comunidad");
                foreach (var child in Channels(guildId).Where(c => (string?)c["parent_id"] == p[1])) child["parent_id"] = null;
                var copy = channel.DeepClone();
                channel.Remove();
                events.Add(("CHANNEL_DELETE", copy));
                return copy;
            case ("PUT", "permissions", 4):
                var entry = new JObject { ["id"] = p[3], ["type"] = o!["type"], ["allow"] = o["allow"]!.ToString(), ["deny"] = o["deny"]!.ToString() };
                var overwrites = (JArray)channel["permission_overwrites"]!;
                overwrites.FirstOrDefault(x => x["id"]!.ToString() == p[3])?.Remove();
                overwrites.Add(entry);
                CheckOverwrites(guildId, overwrites);
                events.Add(("CHANNEL_UPDATE", channel.DeepClone()));
                return null;
            case ("POST", "invites", 3):
                return new JObject { ["code"] = "invita", ["guild"] = new JObject { ["id"] = guildId.ToString(), ["name"] = Guilds[guildId]["name"], ["features"] = new JArray() }, ["channel"] = channel.DeepClone(), ["inviter"] = Users[BotId], ["uses"] = 0, ["max_uses"] = 0, ["max_age"] = o!["max_age"], ["temporary"] = false, ["created_at"] = DateTimeOffset.UtcNow.ToString("O") };
            case ("GET", "messages", 3): return new JArray(Messages[id].AsEnumerable().Reverse().Take(100).Where(_ => !fullPath.Contains("before=")));
            case ("GET", "messages", 4): return Messages[id].FirstOrDefault(m => (string)m["id"]! == p[3]) ?? throw new Rejected(404, "Unknown Message");
            case ("POST", "messages", 3):
                var message = NewMessage(id, Users[BotId], o!);
                Messages[id].Add(message);
                if (o!["$file"] is { } file) Files[(ulong)message["id"]!] = (string)file!;
                events.Add(("MESSAGE_CREATE", With(message, ("guild_id", guildId.ToString()), ("member", MemberWithoutUser(guildId, BotId)))));
                return message;
            case ("PATCH", "messages", 4):
                var target = Messages[id].FirstOrDefault(m => (string)m["id"]! == p[3]) ?? throw new Rejected(404, "Unknown Message");
                CheckMessage(o!);
                foreach (var change in o!.Properties()) target[change.Name] = change.Value;
                return target;
            case ("DELETE", "messages", 4):
                Messages[id].RemoveAll(m => (string)m["id"]! == p[3]);
                return null;
            case ("POST", "messages", 4) when p[3] == "bulk-delete":
                Require(o!["messages"]!.Count() is >= 2 and <= 100, "Entre 2 y 100 mensajes");
                var ids = o["messages"]!.Select(m => m.ToString()).ToHashSet();
                Messages[id].RemoveAll(m => ids.Contains((string)m["id"]!));
                return null;
            case ("PUT", "messages", 7) when p[4] == "reactions":
                Reactions.Add((ulong.Parse(p[3]), Uri.UnescapeDataString(p[5])));
                return null;
        }
        return NotFound(method, string.Join('/', p));
    }

    private JObject NewMessage(ulong channel, JObject author, JObject content)
    {
        CheckMessage(content);
        Require(!string.IsNullOrEmpty((string?)content["content"]) || (content["embeds"] as JArray)?.Count > 0 || content["poll"] != null || content["$file"] != null, "Mensaje vacío");
        return new JObject
        {
            ["id"] = NewId().ToString(), ["channel_id"] = channel.ToString(), ["author"] = author.DeepClone(), ["content"] = content["content"]?.Type == JTokenType.String ? content["content"] : "",
            ["timestamp"] = DateTimeOffset.UtcNow.ToString("O"), ["edited_timestamp"] = null, ["tts"] = false, ["mention_everyone"] = false, ["mentions"] = new JArray(),
            ["mention_roles"] = new JArray(), ["attachments"] = new JArray(), ["embeds"] = content["embeds"] ?? new JArray(), ["pinned"] = false, ["type"] = 0,
            ["components"] = content["components"] ?? new JArray(), ["allowed_mentions"] = content["allowed_mentions"], ["flags"] = content["flags"] ?? 0
        };
    }

    /// <summary>Límites de mensajes, embeds y componentes.</summary>
    private static void CheckMessage(JObject m)
    {
        Require(((string?)m["content"])?.Length is null or <= 2000, "Mensaje de más de 2000 caracteres");
        foreach (var e in m["embeds"] as JArray ?? [])
        {
            Require(((string?)e["title"])?.Length is null or <= 256, "Título de embed demasiado largo");
            Require(((string?)e["description"])?.Length is null or <= 4096, "Descripción de embed demasiado larga");
            foreach (var f in e["fields"] as JArray ?? [])
                Require(((string)f["name"]!).Length is > 0 and <= 256 && f["value"]!.ToString().Length is > 0 and <= 1024, "Campo de embed no válido");
        }
        var rows = m["components"] as JArray ?? [];
        Require(rows.Count <= 5, "Máximo 5 filas de componentes");
        var ids = new HashSet<string>();
        foreach (var row in rows)
        {
            var items = (JArray)row["components"]!;
            Require(items.Count is > 0 and <= 5, "Entre 1 y 5 componentes por fila");
            foreach (var c in items)
            {
                if ((string?)c["custom_id"] is { } id) Require(id.Length is > 0 and <= 100 && ids.Add(id), $"custom_id no válido o repetido: {id}");
                if ((int)c["type"]! == 2)
                {
                    Require(((string?)c["label"])?.Length is null or <= 80, "Texto de botón demasiado largo");
                    Require((int)c["style"]! != 5 || Uri.TryCreate((string?)c["url"], UriKind.Absolute, out _), "Botón de enlace sin URL");
                }
                if ((int)c["type"]! != 3) continue;
                var options = (JArray)c["options"]!;
                Require(items.Count == 1 && options.Count is > 0 and <= 25, "Menú no válido");
                Require(options.Select(x => (string)x["value"]!).Distinct().Count() == options.Count, "Valores de menú repetidos");
                Require((int?)c["max_values"] is null || (int)c["max_values"]! <= options.Count, "max_values mayor que las opciones");
                Require(((string?)c["placeholder"])?.Length is null or <= 150, "Texto de menú demasiado largo");
                foreach (var x in options) Require(((string)x["label"]!).Length <= 100 && ((string?)x["description"])?.Length is null or <= 100, "Opción de menú demasiado larga");
            }
        }
    }

    // ---------------------------------------------------------------- interacciones

    private JToken? Callback(string token, JObject response, List<(string, JToken)> events)
    {
        Require(!InteractionResponses.ContainsKey(token), "Interacción ya respondida");
        var type = (int)response["type"]!;
        if (type == 9)
        {
            Require(((string)response["data"]!["title"]!).Length is > 0 and <= 45, "Título de formulario no válido");
            Require(((string)response["data"]!["custom_id"]!).Length <= 100, "custom_id de formulario no válido");
        }
        else if (type == 4) CheckMessage((JObject)response["data"]!);
        InteractionResponses[token] = response;
        return null;
    }

    private JToken? Webhook(string method, string[] p, JObject o, List<(string, JToken)> events)
    {
        var token = p[2];
        Require(InteractionResponses.ContainsKey(token), "Interacción sin responder", 404);
        if (method is "POST" or "PATCH") CheckMessage(o);
        if (method == "POST") Require(!string.IsNullOrEmpty((string?)o["content"]) || (o["embeds"] as JArray)?.Count > 0 || o["$file"] != null, "Mensaje vacío");
        var message = NewMessage(0, Users[BotId], method == "GET" ? new JObject { ["content"] = "x" } : With(o, ("content", (string?)o["content"] is { Length: > 0 } text ? text : "​")));
        if (method is "POST" or "PATCH")
        {
            if (!Followups.TryGetValue(token, out var list)) Followups[token] = list = [];
            list.Add(o);
        }
        return message;
    }

    private JArray RegisterCommands(JArray commands)
    {
        Require(commands.Count <= 100, "Máximo 100 comandos");
        foreach (var c in commands.Cast<JObject>())
        {
            CheckCommand(c, root: true);
            c["id"] = NewId().ToString();
            c["application_id"] = BotId.ToString();
            c["version"] = NewId().ToString();
        }
        Commands = commands;
        return commands;
    }

    private static void CheckCommand(JObject c, bool root)
    {
        var name = (string)c["name"]!;
        Require(CommandName().IsMatch(name) && name == name.ToLowerInvariant(), $"Nombre de comando no válido: {name}");
        if (((int?)c["type"] ?? 1) == 1 || !root) Require(((string)c["description"]!).Length is > 0 and <= 100, $"Descripción no válida en {name}");
        var options = (c["options"] as JArray ?? []).Cast<JObject>().ToList();
        Require(options.Count <= 25, $"Demasiadas opciones en {name}");
        Require(options.Select(x => (string)x["name"]!).Distinct().Count() == options.Count, $"Opciones repetidas en {name}");
        var optional = false;
        foreach (var option in options)
        {
            if ((int)option["type"]! > 2)
            {
                Require(!((bool?)option["required"] == true && optional), $"En {name}, una opción obligatoria va detrás de una opcional");
                optional |= (bool?)option["required"] != true;
            }
            CheckCommand(option, root: false);
        }
    }

    [GeneratedRegex(@"^[-_'\p{L}\p{N}]{1,32}$")] private static partial Regex CommandName();
}
