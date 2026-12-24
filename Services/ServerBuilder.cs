using System.Collections.Concurrent;
using Discord;
using Discord.Rest;
using DiscordServerSetup.Core;
using DiscordServerSetup.Features;
using DiscordServerSetup.Models;
using DiscordServerSetup.Storage;
using Newtonsoft.Json.Linq;

namespace DiscordServerSetup.Services;

/// <summary>Error que se puede enseñar tal cual a quien administra el servidor.</summary>
public class SetupException(string message) : Exception(message);

/// <param name="Repair">Devuelve a su estado original los roles y canales que hayan cambiado.</param>
/// <param name="RemoveDefaultChannels">Borra los canales por defecto vacíos si el servidor es nuevo.</param>
public record BuildOptions(bool Repair = false, bool RemoveDefaultChannels = false);

public class BuildReport
{
    public int RolesCreated { get; set; }
    public int CategoriesCreated { get; set; }
    public int ChannelsCreated { get; set; }
    public int AlreadyExisting { get; set; }
    public int Repaired { get; set; }
    public int AutoModRules { get; set; }
    public int Panels { get; set; }
    public string? InviteUrl { get; set; }
    public List<string> Warnings { get; } = [];

    public override string ToString() =>
        $"{RolesCreated} roles, {CategoriesCreated} categorías, {ChannelsCreated} canales, " +
        $"{AutoModRules} reglas de AutoMod y {Panels} paneles creados. " +
        $"{AlreadyExisting} elementos ya existían" + (Repaired > 0 ? $" ({Repaired} reparados)." : ".");
}

/// <summary>
/// Monta un servidor completo a partir de una plantilla. Es idempotente: reconoce lo que ya existe, así que se
/// puede repetir o reanudar si se corta a medias. Nunca borra nada que no haya creado Discord por defecto.
/// </summary>
public class ServerBuilder(
    DiscordRestClient rest,
    DiscordRawApi api,
    Database db,
    PanelPublisher panels,
    RoleOrganizer organizer,
    IEnumerable<IPanelFeature> panelFeatures)
{
    // Campos explícitos: la clase anidada Run no puede leer los parámetros del constructor primario.
    private readonly DiscordRestClient _rest = rest;
    private readonly DiscordRawApi _api = api;
    private readonly Database _db = db;
    private readonly RoleOrganizer _organizer = organizer;

    private static readonly HashSet<string> DefaultChannelNames =
        new[] { "general", "Text Channels", "Voice Channels", "Canales de texto", "Canales de voz" }
            .Select(Text.Normalize).ToHashSet();

    private readonly ConcurrentDictionary<ulong, SemaphoreSlim> _locks = new();

    /// <summary>¿Está recién creado? Solo entonces se monta sin que nadie lo pida.</summary>
    public static bool IsFresh(IEnumerable<IGuildChannel> channels, int memberCount) =>
        memberCount <= 10 && channels.Count(c => c is not ICategoryChannel) <= 3;

    public async Task<BuildReport> BuildAsync(ulong guildId, ServerTemplate template, BuildOptions options, Action<string>? progress = null)
    {
        var gate = _locks.GetOrAdd(guildId, _ => new SemaphoreSlim(1, 1));
        if (!await gate.WaitAsync(0)) throw new SetupException("Ya se está montando este servidor. Espera a que termine.");
        try
        {
            return await new Run(this, template, options, progress ?? (_ => { })).ExecuteAsync(guildId);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Publica o actualiza los paneles con botones de un servidor ya montado.</summary>
    public async Task<int> PublishPanelsAsync(RestGuild guild, ServerTemplate template, List<string> warnings)
    {
        var published = 0;
        foreach (var feature in panelFeatures)
        {
            try { published += await feature.PublishAsync(guild, template, panels); }
            catch (Exception ex) { warnings.Add($"Panel de {feature.GetType().Name}: {ex.Message}"); }
        }
        return published;
    }

    /// <summary>Estado de un montaje en curso.</summary>
    private sealed class Run(ServerBuilder owner, ServerTemplate template, BuildOptions options, Action<string> progress)
    {
        private readonly BuildReport _report = new();
        private readonly Dictionary<string, ulong> _roles = new();
        private readonly Dictionary<string, ulong> _channels = new();
        private readonly HashSet<ulong> _claimed = [];
        private RestGuild _guild = null!;
        private List<RestGuildChannel> _existing = [];
        private bool _community;

        public async Task<BuildReport> ExecuteAsync(ulong guildId)
        {
            _guild = await owner._rest.GetGuildAsync(guildId, withCounts: true)
                     ?? throw new SetupException("El bot no está en ese servidor.");
            var me = await _guild.GetCurrentUserAsync();
            // Sin Administrador, Discord oculta canales al bot y los duplicaría; tampoco deja activar Comunidad.
            if (!me.GuildPermissions.Administrator)
                throw new SetupException("El bot necesita el permiso Administrador para montar el servidor. Vuelve a invitarlo con el enlace que muestra al arrancar.");

            _existing = (await _guild.GetChannelsAsync()).ToList();
            var fresh = IsFresh(_existing, _guild.ApproximateMemberCount ?? int.MaxValue);
            // Las salas de los miembros llevan el nombre que ellos quieran: nunca se toman por un canal de la plantilla.
            var rooms = owner._db.GetTempVoices(guildId).ToHashSet();
            _existing.RemoveAll(c => rooms.Contains(c.Id));
            // Al repasar un servidor ya montado, los módulos siguen activos aunque algo falle.
            if (owner._db.GetGuild(guildId) != (template.Id, GuildState.Ready))
                owner._db.SetGuild(guildId, template.Id, GuildState.Building);

            await StepAsync("🎭 Creando roles", CreateRolesAsync);
            await StepAsync("↕️ Ordenando roles", OrderRolesAsync, critical: false);
            await StepAsync("📁 Creando categorías y canales", () => CreateChannelsAsync(needsCommunity: false));
            await StepAsync("⚙️ Ajustando el servidor", ApplySettingsAsync, critical: false);
            if (template.Server.Community)
                await StepAsync("🏘️ Activando Comunidad", EnableCommunityAsync, critical: false);
            await StepAsync("📢 Creando foros, anuncios y escenarios", () => CreateChannelsAsync(needsCommunity: true));
            await StepAsync("🗂️ Ordenando canales", OrderChannelsAsync, critical: false);
            if (template.Features.AutoMod != null)
                await StepAsync("🛡️ Configurando AutoMod", CreateAutoModAsync, critical: false);
            if (_community && template.Server.WelcomeScreen != null)
                await StepAsync("👋 Configurando la pantalla de bienvenida", SetWelcomeScreenAsync, critical: false);
            await StepAsync("👑 Asignando el rol del dueño", AssignOwnerAsync, critical: false);
            await StepAsync("🎛️ Publicando paneles", async () =>
                _report.Panels = await owner.PublishPanelsAsync(_guild, template, _report.Warnings), critical: false);
            await StepAsync("🔗 Creando la invitación permanente", CreateInviteAsync, critical: false);
            if (fresh && options.RemoveDefaultChannels)
                await StepAsync("🧹 Quitando los canales por defecto", RemoveDefaultChannelsAsync, critical: false);

            owner._db.SetGuild(guildId, template.Id, GuildState.Ready);
            progress($"✅ Servidor listo: {_report}");
            return _report;
        }

        /// <summary>Un paso no crítico que falla deja un aviso y el montaje continúa.</summary>
        private async Task StepAsync(string name, Func<Task> work, bool critical = true)
        {
            progress(name);
            try { await work(); }
            catch (Exception ex) when (!critical) { Warn($"{name}: {ex.Message}"); }
        }

        private void Warn(string message)
        {
            _report.Warnings.Add(message);
            Log.Warn(message);
        }

        // ---- Roles ----

        private async Task CreateRolesAsync()
        {
            foreach (var config in template.Roles.OrderByDescending(r => r.Position))
            {
                var permissions = config.GetGuildPermissions();
                var role = Known("role", config.Name) is { } id ? _guild.GetRole(id) : null;
                role ??= _guild.Roles.FirstOrDefault(r =>
                    !r.IsManaged && !_claimed.Contains(r.Id) && Text.Normalize(r.Name) == Text.Normalize(config.Name));

                if (role == null)
                {
                    role = await _guild.CreateRoleAsync(config.Name, permissions, config.GetDiscordColor(), config.Hoist, config.Mentionable);
                    _report.RolesCreated++;
                }
                else
                {
                    _report.AlreadyExisting++;
                    var changed = role.Permissions.RawValue != permissions.RawValue || role.IsHoisted != config.Hoist ||
                                  role.IsMentionable != config.Mentionable || role.Colors.PrimaryColor != config.GetDiscordColor();
                    if (options.Repair && changed)
                    {
                        await role.ModifyAsync(r =>
                        {
                            r.Permissions = permissions;
                            r.Hoist = config.Hoist;
                            r.Mentionable = config.Mentionable;
                            r.Color = config.GetDiscordColor();
                        });
                        _report.Repaired++;
                    }
                }

                _claimed.Add(role.Id);
                _roles[config.Name] = role.Id;
                owner._db.SetResource(_guild.Id, "role", config.Name, role.Id);
            }

            if (template.Server.EveryonePermissions is { } everyone)
            {
                var wanted = PermissionParser.Parse(everyone);
                if (_guild.EveryoneRole.Permissions.RawValue != wanted)
                    await _guild.EveryoneRole.ModifyAsync(r => r.Permissions = new GuildPermissions(wanted));
            }
        }

        private async Task OrderRolesAsync()
        {
            var outOfReach = await owner._organizer.OrganizeAsync(_guild.Id, template);
            if (outOfReach > 0)
                Warn($"{outOfReach} roles están por encima del rol del bot. Súbelo en Ajustes → Roles para que pueda gestionarlos.");
        }

        private async Task AssignOwnerAsync()
        {
            if (template.Server.OwnerRole is not { } name) return;
            var member = await _guild.GetUserAsync(_guild.OwnerId);
            if (member != null && !member.RoleIds.Contains(_roles[name])) await member.AddRoleAsync(_roles[name]);
        }

        // ---- Canales ----

        private async Task CreateChannelsAsync(bool needsCommunity)
        {
            foreach (var category in template.Categories)
            {
                var categoryId = await EnsureCategoryAsync(category);
                for (var i = 0; i < category.Channels.Count; i++)
                    if (category.Channels[i].NeedsCommunity == needsCommunity)
                        await EnsureChannelAsync(category, categoryId, category.Channels[i], i);
            }
        }

        private async Task<ulong> EnsureCategoryAsync(CategoryConfig config)
        {
            var key = config.Name;
            if (_channels.TryGetValue("category:" + key, out var done)) return done;

            var overwrites = Overwrites(PermissionMerger.Merge(config.Permissions));
            var found = Find("category", key, c => c is ICategoryChannel);
            ulong id;
            if (found == null)
            {
                id = (await _guild.CreateCategoryChannelAsync(config.Name, p =>
                {
                    p.Position = config.Position;
                    p.PermissionOverwrites = overwrites;
                })).Id;
                _report.CategoriesCreated++;
            }
            else
            {
                id = found.Id;
                _report.AlreadyExisting++;
                if (options.Repair && !SameOverwrites(found, overwrites))
                {
                    await found.ModifyAsync(p => p.PermissionOverwrites = overwrites);
                    _report.Repaired++;
                }
            }

            _channels["category:" + key] = id;
            owner._db.SetResource(_guild.Id, "category", key, id);
            return id;
        }

        private async Task EnsureChannelAsync(CategoryConfig category, ulong categoryId, ChannelConfig config, int position)
        {
            var overwrites = Overwrites(PermissionMerger.Merge(category.Permissions, config.Permissions));
            var kind = config.Kind;
            if (config.NeedsCommunity && !_community)
            {
                kind = kind == ChannelKind.Stage ? ChannelKind.Voice : ChannelKind.Text;
                if (Find("channel", config.Name, _ => true) == null)
                    Warn($"Sin Comunidad, '{config.Name}' se crea como canal de {(kind == ChannelKind.Voice ? "voz" : "texto")}.");
            }

            var found = Find("channel", config.Name, c => c is not ICategoryChannel);
            ulong id;
            if (found == null)
            {
                id = await CreateChannelAsync(kind, config, categoryId, position, overwrites);
                _report.ChannelsCreated++;
            }
            else
            {
                id = found.Id;
                _report.AlreadyExisting++;
                if (options.Repair && await RepairChannelAsync(found, config, categoryId, overwrites)) _report.Repaired++;
            }

            _channels[config.Name] = id;
            owner._db.SetResource(_guild.Id, "channel", config.Name, id);
        }

        private async Task<ulong> CreateChannelAsync(ChannelKind kind, ChannelConfig config, ulong categoryId, int position, List<Overwrite> overwrites)
        {
            void Common(GuildChannelProperties p)
            {
                p.CategoryId = categoryId;
                p.Position = position;
                p.PermissionOverwrites = overwrites;
            }

            void TextOptions(TextChannelProperties p)
            {
                Common(p);
                if (!string.IsNullOrEmpty(config.Topic)) p.Topic = config.Topic;
                if (config.Slowmode is { } slowmode) p.SlowModeInterval = slowmode;
                if (config.Nsfw is { } nsfw) p.IsNsfw = nsfw;
            }

            switch (kind)
            {
                case ChannelKind.Voice:
                    var voice = await _guild.CreateVoiceChannelAsync(config.Name, p =>
                    {
                        Common(p);
                        if (config.UserLimit is { } limit) p.UserLimit = limit;
                        if (config.Bitrate is { } bitrate) p.Bitrate = Math.Min(bitrate, _guild.MaxBitrate);
                    });
                    if (config.VideoQualityMode is { } quality)
                        await voice.ModifyAsync(p => p.VideoQualityMode = (VideoQualityMode)quality);
                    return voice.Id;

                case ChannelKind.Stage:
                    return (await _guild.CreateStageChannelAsync(config.Name, Common)).Id;

                case ChannelKind.Forum:
                    return await CreateForumAsync(config, categoryId, position, overwrites);

                case ChannelKind.Announcement:
                    return (await _guild.CreateNewsChannelAsync(config.Name, TextOptions)).Id;

                default:
                    return (await _guild.CreateTextChannelAsync(config.Name, TextOptions)).Id;
            }
        }

        private async Task<ulong> CreateForumAsync(ChannelConfig config, ulong categoryId, int position, List<Overwrite> overwrites)
        {
            JObject Tag(ForumTagConfig tag)
            {
                var emoji = Text.ParseEmote(tag.Emoji);
                return new JObject
                {
                    ["name"] = tag.Name,
                    ["moderated"] = tag.ModOnly,
                    ["emoji_id"] = (emoji as Emote)?.Id.ToString(),
                    ["emoji_name"] = (emoji as Emoji)?.Name
                };
            }

            var forum = new JObject
            {
                ["name"] = config.Name,
                ["type"] = (int)ChannelType.Forum,
                ["parent_id"] = categoryId.ToString(),
                ["position"] = position,
                ["available_tags"] = new JArray(config.ForumTags.Select(Tag)),
                ["permission_overwrites"] = new JArray(overwrites.Select(o => new JObject
                {
                    ["id"] = o.TargetId.ToString(),
                    ["type"] = (int)o.TargetType,
                    ["allow"] = o.Permissions.AllowValue.ToString(),
                    ["deny"] = o.Permissions.DenyValue.ToString()
                }))
            };
            if (!string.IsNullOrEmpty(config.Topic)) forum["topic"] = config.Topic;
            if (config.Slowmode is { } slowmode) forum["rate_limit_per_user"] = slowmode;
            if (Enum.TryParse<ForumLayout>(config.DefaultLayout, true, out var layout)) forum["default_forum_layout"] = (int)layout;

            var id = await owner._api.CreateChannelAsync(_guild.Id, forum);
            if (config.RequireTag == true)
            {
                // Discord solo acepta este ajuste al modificar el canal, no al crearlo.
                try { await owner._api.PatchChannelAsync(id, new JObject { ["flags"] = (int)ChannelFlags.RequireTag }); }
                catch (Exception ex) { Warn($"'{config.Name}': no se pudo exigir etiqueta ({ex.Message})"); }
            }
            return id;
        }

        private static async Task<bool> RepairChannelAsync(RestGuildChannel channel, ChannelConfig config, ulong categoryId, List<Overwrite> overwrites)
        {
            var moved = (channel as INestedChannel)?.CategoryId != categoryId;
            var topic = channel is ITextChannel and not IVoiceChannel ? (channel as ITextChannel)!.Topic ?? "" : null;
            var topicChanged = topic != null && topic != (config.Topic ?? "");
            if (!moved && !topicChanged && SameOverwrites(channel, overwrites)) return false;

            if (topicChanged)
                await ((ITextChannel)channel).ModifyAsync(p => p.Topic = config.Topic ?? "");
            if (moved || !SameOverwrites(channel, overwrites))
                await channel.ModifyAsync(p =>
                {
                    p.CategoryId = categoryId;
                    p.PermissionOverwrites = overwrites;
                });
            return true;
        }

        private async Task OrderChannelsAsync()
        {
            var order = new List<ReorderChannelProperties>();
            foreach (var (category, index) in template.Categories.Select((c, i) => (c, i)))
            {
                order.Add(new ReorderChannelProperties(_channels["category:" + category.Name], index));
                order.AddRange(category.Channels.Select((c, i) => new ReorderChannelProperties(_channels[c.Name], i)));
            }
            await _guild.ReorderChannelsAsync(order);
        }

        /// <summary>Recurso ya guardado o, si no, uno con el mismo nombre que aún no se haya emparejado.</summary>
        private RestGuildChannel? Find(string kind, string name, Func<RestGuildChannel, bool> filter)
        {
            var known = Known(kind, name);
            var channel = _existing.FirstOrDefault(c => c.Id == known && filter(c)) ??
                          _existing.FirstOrDefault(c => filter(c) && !_claimed.Contains(c.Id) && IsNamed(c.Name, name));
            if (channel != null) _claimed.Add(channel.Id);
            return channel;
        }

        private bool IsNamed(string actual, string wanted)
        {
            if (Text.Normalize(actual) == Text.Normalize(wanted)) return true;
            // El contador de miembros va cambiando de nombre: "👥 Miembros: 120".
            return template.Features.MemberCounter is { } counter && counter.Channel == wanted &&
                   counter.Format.Split("{miembros}")[0] is { Length: > 0 } prefix && actual.StartsWith(prefix, StringComparison.Ordinal);
        }

        private ulong? Known(string kind, string name) => owner._db.GetResource(_guild.Id, kind, name);

        private List<Overwrite> Overwrites(IEnumerable<MergedOverwrite> merged) =>
            merged.Select(o => new Overwrite(
                o.IsEveryone ? _guild.EveryoneRole.Id : _roles[o.Target],
                PermissionTarget.Role,
                new OverwritePermissions(o.Allow, o.Deny))).ToList();

        private static bool SameOverwrites(IGuildChannel channel, List<Overwrite> wanted) =>
            channel.PermissionOverwrites
                .Select(o => (o.TargetId, o.Permissions.AllowValue, o.Permissions.DenyValue)).ToHashSet()
                .SetEquals(wanted.Select(o => (o.TargetId, o.Permissions.AllowValue, o.Permissions.DenyValue)));

        // ---- Ajustes ----

        private async Task ApplySettingsAsync()
        {
            var s = template.Server;
            var changes = new JObject
            {
                ["verification_level"] = (int)Enum.Parse<VerificationLevel>(s.VerificationLevel),
                ["default_message_notifications"] = (int)DefaultMessageNotifications.MentionsOnly,
                ["explicit_content_filter"] = (int)ExplicitContentFilterLevel.AllMembers
            };
            if (s.AfkChannel != null)
            {
                changes["afk_channel_id"] = _channels[s.AfkChannel].ToString();
                changes["afk_timeout"] = s.AfkTimeoutSeconds;
            }
            if (template.Features.Welcome is { } welcome)
            {
                // El bot ya da la bienvenida: el canal de sistema queda solo para los avisos de mejoras (boosts).
                changes["system_channel_id"] = _channels.TryGetValue(welcome.Channel, out var id) ? id.ToString() : null;
                changes["system_channel_flags"] = (int)(SystemChannelMessageDeny.WelcomeMessage |
                                                        SystemChannelMessageDeny.GuildSetupTip |
                                                        SystemChannelMessageDeny.WelcomeMessageReply);
            }
            await owner._api.PatchGuildAsync(_guild.Id, changes);
        }

        private async Task EnableCommunityAsync()
        {
            await owner._api.EnableCommunityAsync(_guild.Id, _channels[template.Server.RulesChannel],
                _channels[template.Server.UpdatesChannel], template.Server.Locale);
            await _guild.UpdateAsync();   // Discord.Net mira en esta copia si el servidor tiene Comunidad
            _community = true;
        }

        private async Task SetWelcomeScreenAsync()
        {
            var screen = template.Server.WelcomeScreen!;
            await _guild.ModifyWelcomeScreenAsync(true,
                screen.Channels.Select(c => new WelcomeScreenChannelProperties(
                    _channels[c.Channel], c.Description, Text.ParseEmote(c.Emoji))).ToArray(),
                screen.Description);
        }

        private async Task CreateAutoModAsync()
        {
            var config = template.Features.AutoMod!;
            var existing = await ((IGuild)_guild).GetAutoModRulesAsync();
            var exempt = config.ExemptRoles.Select(r => _roles[r]).ToArray();
            var logChannel = template.Features.Logs is { } logs ? _channels[logs.Channel] : (ulong?)null;

            async Task Rule(string name, AutoModTriggerType trigger, Action<AutoModRuleProperties> configure, TimeSpan? timeout = null)
            {
                // Discord admite una sola regla de spam, de menciones y de listas predefinidas por servidor.
                var single = trigger != AutoModTriggerType.Keyword;
                if (existing.Any(r => r.Name == name || (single && r.TriggerType == trigger))) { _report.AlreadyExisting++; return; }

                var actions = new List<AutoModRuleActionProperties>
                {
                    new() { Type = AutoModActionType.BlockMessage, CustomMessage = "Tu mensaje incumple las normas de este servidor." }
                };
                if (logChannel != null) actions.Add(new() { Type = AutoModActionType.SendAlertMessage, ChannelId = logChannel });
                if (timeout != null) actions.Add(new() { Type = AutoModActionType.Timeout, TimeoutDuration = timeout });

                try
                {
                    await _guild.CreateAutoModRuleAsync(p =>
                    {
                        p.Name = name;
                        p.EventType = AutoModEventType.MessageSend;
                        p.TriggerType = trigger;
                        p.Enabled = true;
                        p.ExemptRoles = exempt;
                        p.Actions = actions.ToArray();
                        configure(p);
                    });
                    _report.AutoModRules++;
                }
                catch (Exception ex) { Warn($"AutoMod '{name}': {ex.Message}"); }
            }

            if (config.BlockInvites)
                await Rule("Invitaciones a otros servidores", AutoModTriggerType.Keyword, p => p.RegexPatterns =
                    new[] { @"discord(?:app)?\.com/invite/[a-z0-9-]+", @"discord\.gg/[a-z0-9-]+" });
            if (config.BlockSpam)
                await Rule("Spam", AutoModTriggerType.Spam, _ => { });
            if (config.MentionLimit > 0)
                await Rule("Exceso de menciones", AutoModTriggerType.MentionSpam, p =>
                {
                    p.MentionLimit = config.MentionLimit;
                    p.MentionRaidProtectionEnabled = true;
                }, TimeSpan.FromMinutes(10));
            var presets = new List<KeywordPresetTypes>();
            if (config.BlockSlurs) presets.Add(KeywordPresetTypes.Slurs);
            if (config.BlockSexualContent) presets.Add(KeywordPresetTypes.SexualContent);
            if (presets.Count > 0)
                await Rule("Insultos y contenido sexual", AutoModTriggerType.KeywordPreset, p => p.Presets = presets.ToArray());
            if (config.BlockedWords.Count > 0)
                await Rule("Palabras prohibidas", AutoModTriggerType.Keyword, p => p.KeywordFilter = config.BlockedWords.ToArray());
        }

        private async Task CreateInviteAsync()
        {
            var name = template.Features.Welcome?.Channel ?? template.Server.RulesChannel;
            if (await _guild.GetChannelAsync(_channels[name]) is INestedChannel channel)
                _report.InviteUrl = (await channel.CreateInviteAsync(maxAge: null, maxUses: null)).Url;
        }

        private async Task RemoveDefaultChannelsAsync()
        {
            var untouched = _existing.Where(c => !_claimed.Contains(c.Id) && DefaultChannelNames.Contains(Text.Normalize(c.Name))).ToList();
            foreach (var channel in untouched.Where(c => c is not ICategoryChannel))
            {
                if (channel is IMessageChannel text and not IVoiceChannel)
                {
                    var messages = await text.GetMessagesAsync(20).FlattenAsync();
                    if (messages.Any(m => m is IUserMessage && !m.Author.IsBot)) continue;   // alguien ya ha escrito
                }
                await channel.DeleteAsync();
            }

            var remaining = await _guild.GetChannelsAsync();
            foreach (var category in untouched.OfType<RestCategoryChannel>())
                if (!remaining.Any(c => c is INestedChannel nested && nested.CategoryId == category.Id))
                    await category.DeleteAsync();
        }
    }
}
