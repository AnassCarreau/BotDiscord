using DiscordServerSetup.Core;

namespace DiscordServerSetup.Models;

/// <summary>Bot externo de Data/bots.json.</summary>
public class CatalogBot
{
    public string Name { get; set; } = "";
    public ulong ClientId { get; set; }

    /// <summary>
    /// Texto que debe aparecer en el nombre de usuario del bot. Se comprueba contra Discord antes de
    /// enseñar el enlace, para no invitar nunca a un impostor si el ID fuese incorrecto.
    /// </summary>
    public string UsernameContains { get; set; } = "";

    public string Purpose { get; set; } = "";
    public string Website { get; set; } = "";

    /// <summary>Permisos que se piden al invitarlo: los mínimos para su función.</summary>
    public List<string> Permissions { get; set; } = new();

    /// <summary>Lo que hay que hacer en su panel tras invitarlo (no se puede automatizar).</summary>
    public List<string> NextSteps { get; set; } = new();

    public string InviteUrl(ulong guildId) =>
        $"https://discord.com/oauth2/authorize?client_id={ClientId}&scope=bot+applications.commands" +
        $"&permissions={PermissionParser.Parse(Permissions)}&guild_id={guildId}&disable_guild_select=true";

    public bool MatchesUsername(string username) =>
        Letters(username).Contains(Letters(UsernameContains), StringComparison.Ordinal);

    private static string Letters(string s) =>
        new(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
}
