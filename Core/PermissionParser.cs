using Discord;

namespace DiscordServerSetup.Core;

/// <summary>
/// Convierte nombres de permisos en bits de Discord. Un nombre desconocido es un error:
/// ignorarlo dejaría roles o canales con permisos distintos de los que pide la plantilla.
/// </summary>
public static class PermissionParser
{
    private static readonly Dictionary<string, ulong> Bits = Build();

    /// <summary>Permisos que nunca debe tener un rol que los miembros consigan por su cuenta.</summary>
    public const ulong Dangerous =
        (ulong)(GuildPermission.Administrator | GuildPermission.ManageGuild | GuildPermission.ManageRoles |
                GuildPermission.ManageChannels | GuildPermission.ManageWebhooks | GuildPermission.ManageMessages |
                GuildPermission.ManageThreads | GuildPermission.ManageNicknames | GuildPermission.ManageEvents |
                GuildPermission.ManageEmojisAndStickers | GuildPermission.KickMembers | GuildPermission.BanMembers |
                GuildPermission.ModerateMembers | GuildPermission.MentionEveryone | GuildPermission.MuteMembers |
                GuildPermission.DeafenMembers | GuildPermission.MoveMembers | GuildPermission.ViewAuditLog);

    public static bool TryParse(string name, out ulong bit) => Bits.TryGetValue(name.Trim(), out bit);

    public static ulong Parse(IEnumerable<string>? names)
    {
        ulong value = 0;
        foreach (var name in names ?? [])
        {
            if (!TryParse(name, out var bit))
                throw new FormatException($"Permiso desconocido: '{name}'");
            value |= bit;
        }
        return value;
    }

    public static List<string> ToNames(ulong value) =>
        Enum.GetValues<GuildPermission>()
            .Where(p => (value & (ulong)p) != 0)
            .Select(p => p.ToString())
            .Distinct()
            .ToList();

    private static Dictionary<string, ulong> Build()
    {
        var map = new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in Enum.GetNames<GuildPermission>())
            map[name] = (ulong)Enum.Parse<GuildPermission>(name);

        // Nombres que muestra la documentación de Discord y que la librería llama de otra forma.
        map["ManageChannel"] = map["ManageChannels"];
        map["ManagePermissions"] = map["ManageRoles"];
        map["UseVoiceActivation"] = map["UseVAD"];
        map["ManageGuildExpressions"] = map["ManageEmojisAndStickers"];
        map["TimeoutMembers"] = map["ModerateMembers"];
        return map;
    }
}
