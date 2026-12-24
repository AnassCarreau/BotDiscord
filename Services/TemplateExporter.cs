using Discord;
using Discord.Rest;
using DiscordServerSetup.Core;
using DiscordServerSetup.Models;
using Newtonsoft.Json;

namespace DiscordServerSetup.Services;

/// <summary>Convierte un servidor existente en una plantilla reutilizable, con sus permisos.</summary>
public static class TemplateExporter
{
    private static readonly JsonSerializerSettings Json = new()
    {
        Formatting = Formatting.Indented,
        NullValueHandling = NullValueHandling.Ignore
    };

    /// <returns>Archivos de la plantilla: nombre y contenido.</returns>
    public static async Task<Dictionary<string, string>> ExportAsync(RestGuild guild)
    {
        var channels = await guild.GetChannelsAsync();
        var (roles, roleNames) = ExportRoles(guild);
        var categories = ExportChannels(guild, channels, roleNames);

        var texts = categories.SelectMany(c => c.Channels).Where(c => c.Kind == ChannelKind.Text).Select(c => c.Name).ToList();
        string NameOf(ulong? id) => channels.FirstOrDefault(c => c.Id == id)?.Name ?? texts.FirstOrDefault() ?? "";
        var template = new ServerTemplate
        {
            Name = guild.Name,
            Description = Text.Truncate($"Exportada de {guild.Name}", 100),
            Server = new ServerSettingsConfig
            {
                Community = guild.Features.HasFeature(GuildFeature.Community),
                VerificationLevel = guild.VerificationLevel.ToString(),
                RulesChannel = NameOf(guild.RulesChannelId),
                UpdatesChannel = NameOf(guild.PublicUpdatesChannelId),
                EveryonePermissions = PermissionParser.ToNames(guild.EveryoneRole.Permissions.RawValue & ~PermissionParser.Dangerous)
            }
        };

        return new Dictionary<string, string>
        {
            ["template.json"] = JsonConvert.SerializeObject(template, Json),
            ["roles.json"] = JsonConvert.SerializeObject(new RolesData { Roles = roles }, Json),
            ["channels.json"] = JsonConvert.SerializeObject(new ChannelsData { Categories = categories }, Json)
        };
    }

    public static async Task<string> ExportToFolderAsync(RestGuild guild, string root)
    {
        var folder = Path.Combine(root, $"exportada-{DateTime.Now:yyyyMMdd-HHmmss}");
        Directory.CreateDirectory(folder);
        foreach (var (name, content) in await ExportAsync(guild))
            await File.WriteAllTextAsync(Path.Combine(folder, name), content);
        return folder;
    }

    private static (List<RoleConfig>, Dictionary<ulong, string>) ExportRoles(RestGuild guild)
    {
        var names = new Dictionary<ulong, string>();
        var used = new HashSet<string>();
        var result = new List<RoleConfig>();
        foreach (var role in guild.Roles.Where(r => !r.IsManaged && r.Id != guild.EveryoneRole.Id).OrderByDescending(r => r.Position))
        {
            names[role.Id] = Unique(role.Name, used);
            var moderates = (role.Permissions.RawValue & PermissionParser.Dangerous) != 0;
            result.Add(new RoleConfig
            {
                Name = names[role.Id],
                Color = role.Colors.PrimaryColor.RawValue == 0 ? null : $"#{role.Colors.PrimaryColor.RawValue:X6}",
                Hoist = role.IsHoisted,
                Mentionable = role.IsMentionable,
                Position = role.Position,
                Category = moderates ? "Staff" : null,
                Permissions = PermissionParser.ToNames(role.Permissions.RawValue)
            });
        }
        return (result, names);
    }

    private static List<CategoryConfig> ExportChannels(RestGuild guild, IReadOnlyCollection<RestGuildChannel> channels, Dictionary<ulong, string> roles)
    {
        var used = new HashSet<string>();
        List<PermissionOverwriteConfig> Permissions(RestGuildChannel channel) => channel.PermissionOverwrites
            .Where(o => o.TargetType == PermissionTarget.Role && (o.TargetId == guild.EveryoneRole.Id || roles.ContainsKey(o.TargetId)))
            .Select(o => new PermissionOverwriteConfig
            {
                Target = o.TargetId == guild.EveryoneRole.Id ? "everyone" : roles[o.TargetId],
                Allow = PermissionParser.ToNames(o.Permissions.AllowValue),
                Deny = PermissionParser.ToNames(o.Permissions.DenyValue)
            }).ToList();

        List<ChannelConfig> Children(ulong? categoryId) => channels
            .Where(c => c is INestedChannel and not IThreadChannel && ((INestedChannel)c).CategoryId == categoryId)
            .OrderBy(c => c.Position).Select((c, i) => new ChannelConfig
            {
                Name = Unique(c.Name, used),
                Type = c switch
                {
                    IStageChannel => "stage",
                    IVoiceChannel => "voice",
                    IForumChannel => "forum",
                    INewsChannel => "announcement",
                    _ => "text"
                },
                Topic = c switch { IVoiceChannel => null, ITextChannel t => t.Topic, IForumChannel f => f.Topic, _ => null },
                Slowmode = c is ITextChannel text and not (IVoiceChannel or INewsChannel) && text.SlowModeInterval > 0 ? text.SlowModeInterval : null,
                UserLimit = c is IVoiceChannel { UserLimit: > 0 } voice and not IStageChannel ? voice.UserLimit : null,
                Bitrate = c is IVoiceChannel v and not IStageChannel ? v.Bitrate : null,
                RequireTag = c is IForumChannel withFlags && withFlags.Flags.HasFlag(ChannelFlags.RequireTag) ? true : null,
                DefaultLayout = c is IForumChannel { DefaultLayout: not ForumLayout.Default } shown ? shown.DefaultLayout.ToString() : null,
                ForumTags = c is IForumChannel tagged ? tagged.Tags.Select(t => new ForumTagConfig
                {
                    Name = t.Name,
                    Emoji = t.Emoji is Emoji emoji ? emoji.Name : null,   // los personalizados no existen en otro servidor
                    ModOnly = t.IsModerated
                }).ToList() : [],
                Position = i,
                Permissions = Permissions(c)
            }).ToList();

        var result = channels.OfType<RestCategoryChannel>().OrderBy(c => c.Position).Select((c, i) => new CategoryConfig
        {
            Name = c.Name,
            Position = i + 1,
            Permissions = Permissions(c),
            Channels = Children(c.Id)
        }).ToList();
        if (Children(null) is { Count: > 0 } loose)
            result.Insert(0, new CategoryConfig { Name = "Sin categoría", Position = 0, Channels = loose });
        return result;
    }

    /// <summary>En una plantilla los nombres son la clave, así que los repetidos se numeran.</summary>
    private static string Unique(string name, HashSet<string> used)
    {
        var candidate = name;
        for (var i = 2; !used.Add(Text.Normalize(candidate)); i++) candidate = $"{name}-{i}";
        return candidate;
    }
}
