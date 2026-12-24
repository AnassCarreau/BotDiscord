using Discord;
using DiscordServerSetup.Core;

namespace DiscordServerSetup.Models;

public class RolesData
{
    public List<RoleConfig> Roles { get; set; } = new();
}

public class RoleConfig
{
    public string Name { get; set; } = "";
    public string? Color { get; set; }
    public bool Hoist { get; set; }
    public bool Mentionable { get; set; }

    /// <summary>Solo indica el orden relativo; la posición real la calcula <c>RolePlanner</c>.</summary>
    public int Position { get; set; }

    public string? Category { get; set; }
    public string? Description { get; set; }
    public List<string>? Permissions { get; set; }

    /// <summary>Los roles de staff quedan por encima de los bots externos.</summary>
    public bool IsStaff => string.Equals(Category, "Staff", StringComparison.OrdinalIgnoreCase);

    public Color GetDiscordColor() =>
        Text.TryParseColor(Color, out var color) ? color : Discord.Color.Default;

    public GuildPermissions GetGuildPermissions() => new(PermissionParser.Parse(Permissions));
}
