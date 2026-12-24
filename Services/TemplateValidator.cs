using Discord;
using DiscordServerSetup.Core;
using DiscordServerSetup.Models;

namespace DiscordServerSetup.Services;

/// <summary>
/// Comprueba una plantilla sin conectarse a Discord: límites de la API, referencias rotas y
/// roles peligrosos que un miembro podría conseguir por su cuenta.
/// </summary>
public static class TemplateValidator
{
    public static List<string> Validate(ServerTemplate t, IReadOnlyDictionary<string, CatalogBot> bots)
    {
        var problems = new List<string>();
        void Check(bool ok, string message) { if (!ok) problems.Add(message); }

        var roles = t.Roles.GroupBy(r => r.Name).ToDictionary(g => g.Key, g => g.First());
        var channels = t.AllChannels.GroupBy(c => c.Name).ToDictionary(g => g.Key, g => g.First());

        void Permissions(IEnumerable<string>? names, string where)
        {
            foreach (var name in names ?? [])
                Check(PermissionParser.TryParse(name, out _), $"{where}: permiso desconocido '{name}'");
        }

        void Role(string? name, string where, bool selfService = false, bool required = true)
        {
            if (string.IsNullOrEmpty(name)) { Check(!required, $"{where}: falta el rol"); return; }
            if (!roles.TryGetValue(name, out var role)) { problems.Add($"{where}: no existe el rol '{name}'"); return; }
            if (!selfService) return;
            var granted = (role.Permissions ?? [])
                .Where(p => PermissionParser.TryParse(p, out var bit) && (bit & PermissionParser.Dangerous) != 0);
            Check(!granted.Any(), $"{where}: el rol '{name}' se consigue solo y tiene permisos de moderación ({string.Join(", ", granted)})");
        }

        void Channel(string? name, string where, params ChannelKind[] kinds)
        {
            if (string.IsNullOrEmpty(name)) { problems.Add($"{where}: falta el canal"); return; }
            if (!channels.TryGetValue(name, out var channel)) { problems.Add($"{where}: no existe el canal '{name}'"); return; }
            Check(kinds.Contains(channel.Kind), $"{where}: el canal '{name}' es de tipo {channel.Type}, y debe ser {string.Join(" o ", kinds)}");
        }

        void TextChannel(string? name, string where) => Channel(name, where, ChannelKind.Text, ChannelKind.Announcement);

        void Panel(PanelConfig p, string where)
        {
            TextChannel(p.Channel, where);
            Check(p.Title.Length is > 0 and <= EmbedBuilder.MaxTitleLength, $"{where}: el título está vacío o es demasiado largo");
            Check(p.Message.Length is > 0 and <= EmbedBuilder.MaxDescriptionLength, $"{where}: el mensaje está vacío o es demasiado largo");
        }

        // ---- Datos generales ----
        Check(t.Name.Length > 0, "template.json: falta Name");
        Check(t.Description.Length is > 0 and <= 100, "template.json: Description debe tener entre 1 y 100 caracteres");
        Check(Text.TryParseColor(t.Color, out _), $"template.json: color no válido '{t.Color}'");
        Check(TimeZoneInfo.TryFindSystemTimeZoneById(t.TimeZone, out _), $"template.json: zona horaria desconocida '{t.TimeZone}'");

        // ---- Roles ----
        Check(t.Roles.Count <= 249, "roles.json: Discord admite como máximo 250 roles");
        foreach (var duplicate in t.Roles.GroupBy(r => Text.Normalize(r.Name)).Where(g => g.Count() > 1))
            problems.Add($"roles.json: rol repetido '{duplicate.First().Name}'");
        foreach (var role in t.Roles)
        {
            Check(role.Name.Length <= 100, $"Rol '{role.Name}': nombre demasiado largo");
            Check(role.Color == null || Text.TryParseColor(role.Color, out _), $"Rol '{role.Name}': color no válido '{role.Color}'");
            Permissions(role.Permissions, $"Rol '{role.Name}'");
        }

        // ---- Canales ----
        Check(t.Categories.Count + t.AllChannels.Count() <= 500, "channels.json: Discord admite como máximo 500 canales");
        foreach (var duplicate in t.AllChannels.GroupBy(c => Text.Normalize(c.Name)).Where(g => g.Count() > 1))
            problems.Add($"channels.json: canal repetido '{duplicate.First().Name}'");
        foreach (var duplicate in t.Categories.GroupBy(c => Text.Normalize(c.Name)).Where(g => g.Count() > 1))
            problems.Add($"channels.json: categoría repetida '{duplicate.First().Name}'");

        void Overwrites(IEnumerable<PermissionOverwriteConfig> entries, string where)
        {
            foreach (var entry in entries)
            {
                if (!entry.IsEveryone) Role(entry.Target, where);
                Permissions(entry.Allow, where);
                Permissions(entry.Deny, where);
                Check(!(entry.Allow ?? []).Intersect(entry.Deny ?? [], StringComparer.OrdinalIgnoreCase).Any(),
                    $"{where}: '{entry.Target}' permite y deniega lo mismo");
            }
        }

        foreach (var category in t.Categories)
        {
            Check(category.Name.Length is > 0 and <= 100, $"Categoría '{category.Name}': nombre vacío o demasiado largo");
            Check(category.Channels.Count <= 50, $"Categoría '{category.Name}': máximo 50 canales");
            Overwrites(category.Permissions, $"Categoría '{category.Name}'");
            foreach (var channel in category.Channels)
            {
                var where = $"Canal '{channel.Name}'";
                Check(channel.Name.Length is > 0 and <= 100, $"{where}: nombre vacío o demasiado largo");
                Check(channel.Kind != ChannelKind.Unknown, $"{where}: tipo desconocido '{channel.Type}'");
                Check((channel.Topic?.Length ?? 0) <= 1024, $"{where}: tema demasiado largo");
                Check(channel.Slowmode is null or (>= 0 and <= 21600), $"{where}: Slowmode debe estar entre 0 y 21600");
                Check(channel.UserLimit is null or (>= 0 and <= 99), $"{where}: UserLimit debe estar entre 0 y 99");
                Check(channel.Bitrate is null or (>= 8000 and <= 384000), $"{where}: Bitrate fuera de rango");
                Check(channel.ForumTags.Count <= 20, $"{where}: máximo 20 etiquetas");
                foreach (var tag in channel.ForumTags)
                    Check(tag.Name.Length is > 0 and <= 20, $"{where}: la etiqueta '{tag.Name}' debe tener entre 1 y 20 caracteres");
                Overwrites(channel.Permissions, where);
            }
        }

        // ---- Ajustes del servidor ----
        var s = t.Server;
        Check(Enum.TryParse<VerificationLevel>(s.VerificationLevel, out var level), $"Server: VerificationLevel desconocido '{s.VerificationLevel}'");
        TextChannel(s.RulesChannel, "Server.RulesChannel");
        Channel(s.UpdatesChannel, "Server.UpdatesChannel", ChannelKind.Text);
        if (s.Community) Check(level >= VerificationLevel.Low, "Server: Comunidad exige VerificationLevel Low o superior");
        if (s.AfkChannel != null) Channel(s.AfkChannel, "Server.AfkChannel", ChannelKind.Voice);
        Check(s.AfkTimeoutSeconds is 60 or 300 or 900 or 1800 or 3600, "Server: AfkTimeoutSeconds debe ser 60, 300, 900, 1800 o 3600");
        Role(s.OwnerRole, "Server.OwnerRole", required: false);
        Role(s.BotRole, "Server.BotRole", required: false);
        Role(s.MutedRole, "Server.MutedRole", required: false);
        Permissions(s.EveryonePermissions, "Server.EveryonePermissions");
        Check((PermissionParser.Dangerous & SafeParse(s.EveryonePermissions)) == 0, "Server: @everyone no puede tener permisos de moderación");
        if (s.WelcomeScreen is { } screen)
        {
            Check(s.Community, "Server.WelcomeScreen necesita Community");
            Check(screen.Description.Length <= 140, "Server.WelcomeScreen: descripción de más de 140 caracteres");
            Check(screen.Channels.Count is > 0 and <= 5, "Server.WelcomeScreen: entre 1 y 5 canales");
            foreach (var channel in screen.Channels)
            {
                Check(channels.ContainsKey(channel.Channel), $"Server.WelcomeScreen: no existe el canal '{channel.Channel}'");
                Check(channel.Description.Length is > 0 and <= 50, $"Server.WelcomeScreen: descripción de '{channel.Channel}' vacía o de más de 50 caracteres");
            }
        }

        // ---- Módulos ----
        var f = t.Features;
        if (f.Welcome is { } welcome)
        {
            Panel(welcome, "Welcome");
            Role(welcome.AutoRole, "Welcome.AutoRole", selfService: true, required: false);
            Check(welcome.AutoRole == null || f.Verification == null, "Welcome.AutoRole anula la verificación: usa solo uno de los dos");
        }
        if (f.Rules is { } rules) Panel(rules, "Rules");
        if (f.Verification is { } verification)
        {
            Panel(verification, "Verification");
            Role(verification.Role, "Verification.Role", selfService: true);
        }
        if (f.SelfRoles is { } selfRoles)
        {
            Panel(selfRoles, "SelfRoles");
            Check(selfRoles.Groups.Count is > 0 and <= 5, "SelfRoles: entre 1 y 5 grupos (límite de menús por mensaje)");
            Check(selfRoles.Groups.Select(g => g.Id).Distinct().Count() == selfRoles.Groups.Count, "SelfRoles: Id de grupo repetido");
            foreach (var group in selfRoles.Groups)
            {
                Check(group.Roles.Count is > 0 and <= 25, $"SelfRoles '{group.Id}': entre 1 y 25 roles");
                foreach (var role in group.Roles) Role(role, $"SelfRoles '{group.Id}'", selfService: true);
            }
        }
        if (f.Levels is { } levels)
        {
            if (levels.AnnounceChannel != null) TextChannel(levels.AnnounceChannel, "Levels.AnnounceChannel");
            Check(levels.XpMin > 0 && levels.XpMax >= levels.XpMin, "Levels: XpMin/XpMax no válidos");
            foreach (var reward in levels.Rewards) Role(reward.Role, $"Levels, nivel {reward.Level}", selfService: true);
        }
        if (f.Economy is { } economy)
        {
            Check(economy.WorkMin > 0 && economy.WorkMax >= economy.WorkMin, "Economy: WorkMin/WorkMax no válidos");
            Check(economy.CrimeMin > 0 && economy.CrimeMax >= economy.CrimeMin, "Economy: CrimeMin/CrimeMax no válidos");
            Check(economy.CrimeSuccessPercent is > 0 and < 100, "Economy: CrimeSuccessPercent debe estar entre 1 y 99");
            Check(economy.Shop.Count <= 25, "Economy: máximo 25 artículos en la tienda");
            foreach (var item in economy.Shop)
            {
                Role(item.Role, "Economy.Shop", selfService: true);
                Check(item.Price > 0, $"Economy.Shop: precio no válido en '{item.Role}'");
            }
        }
        if (f.Tickets is { } tickets)
        {
            Panel(tickets, "Tickets");
            Check(t.Categories.Any(c => c.Name == tickets.Category), $"Tickets: no existe la categoría '{tickets.Category}'");
            Check(tickets.StaffRoles.Count > 0, "Tickets: falta StaffRoles");
            foreach (var role in tickets.StaffRoles) Role(role, "Tickets.StaffRoles");
            Check(tickets.Types.Count is > 0 and <= 5, "Tickets: entre 1 y 5 tipos");
            Check(tickets.Types.Select(x => x.Id).Distinct().Count() == tickets.Types.Count, "Tickets: Id de tipo repetido");
        }
        if (f.TempVoice is { } voice) Channel(voice.HubChannel, "TempVoice.HubChannel", ChannelKind.Voice);
        if (f.Confessions is { } confessions) Panel(confessions, "Confessions");
        if (f.Giveaways is { } giveaways)
        {
            TextChannel(giveaways.Channel, "Giveaways");
            Role(giveaways.PingRole, "Giveaways.PingRole", required: false);
        }
        if (f.Birthdays is { } birthdays)
        {
            TextChannel(birthdays.Channel, "Birthdays");
            Role(birthdays.Role, "Birthdays.Role", selfService: true, required: false);
        }
        if (f.Suggestions is { } suggestions) Channel(suggestions.ForumChannel, "Suggestions", ChannelKind.Forum);
        if (f.Logs is { } logs) TextChannel(logs.Channel, "Logs");
        foreach (var action in f.Moderation?.WarnActions ?? [])
        {
            Check(action.Action is "timeout" or "kick" or "ban", $"Moderation: acción desconocida '{action.Action}'");
            Check(action.Count > 0 && action.Minutes is > 0 and <= 40320, "Moderation: Count o Minutes fuera de rango");
        }
        foreach (var role in f.AutoMod?.ExemptRoles ?? []) Role(role, "AutoMod.ExemptRoles");
        if (f.AntiRaid is { } raid) Check(raid is { Joins: > 1, Seconds: > 0, PauseInvitesMinutes: > 0 and <= 1440 }, "AntiRaid: valores fuera de rango");
        if (f.MemberCounter is { } counter) Channel(counter.Channel, "MemberCounter", ChannelKind.Voice);
        if (f.FreeGames is { } games)
        {
            TextChannel(games.Channel, "FreeGames");
            Role(games.PingRole, "FreeGames.PingRole", required: false);
        }
        if (f.PrayerTimes is { } prayer)
        {
            TextChannel(prayer.Channel, "PrayerTimes");
            Check(prayer.Cities.Count is > 0 and <= 10, "PrayerTimes: entre 1 y 10 ciudades");
        }
        if (f.DailyVerse is { } verse)
        {
            TextChannel(verse.Channel, "DailyVerse");
            Check(verse.Hour is >= 0 and <= 23, "DailyVerse: Hour debe estar entre 0 y 23");
        }

        // ---- Bots externos ----
        foreach (var bot in t.Bots)
        {
            Check(bots.ContainsKey(bot.Id), $"Bots: '{bot.Id}' no está en Data/bots.json");
            foreach (var channel in bot.Channels)
                Check(channels.ContainsKey(channel), $"Bots '{bot.Id}': no existe el canal '{channel}'");
        }
        if (t.Bots.Count > 0) Channel(t.BotsChannel, "BotsChannel", ChannelKind.Text);
        Check(t.Bots.Count <= 20, "Bots: máximo 20 por plantilla");

        return problems;
    }

    private static ulong SafeParse(IEnumerable<string>? names) =>
        (names ?? []).Aggregate(0UL, (value, name) => PermissionParser.TryParse(name, out var bit) ? value | bit : value);
}
