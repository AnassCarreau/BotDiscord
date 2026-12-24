using Discord;
using Discord.Rest;
using Discord.WebSocket;
using DiscordServerSetup.Core;
using DiscordServerSetup.Models;
using DiscordServerSetup.Services;
using DiscordServerSetup.Storage;

namespace DiscordServerSetup.Features;

/// <summary>Panel de autoroles con un menú por grupo.</summary>
public class SelfRolesFeature(GuildRegistry registry, Database db) : IPanelFeature
{
    public async Task<int> PublishAsync(RestGuild guild, ServerTemplate template, PanelPublisher panels)
    {
        if (template.Features.SelfRoles is not { } config) return 0;

        var components = new ComponentBuilder();
        foreach (var group in config.Groups)
        {
            var menu = new SelectMenuBuilder()
                .WithCustomId($"roles:{group.Id}")
                .WithPlaceholder(group.Title)
                .WithMinValues(0)
                .WithMaxValues(Limit(group));
            foreach (var role in group.Roles)
                menu.AddOption(Text.Truncate(role, 100), db.GetResource(guild.Id, "role", role)!.Value.ToString());
            components.WithSelectMenu(menu);
        }
        await panels.PublishAsync(guild, "selfroles", config.Channel, Embeds.Panel(template, config), components.Build());
        return 1;
    }

    /// <summary>Deja al usuario exactamente con los roles elegidos de ese grupo.</summary>
    public async Task<(List<IRole> Added, List<IRole> Removed)?> ApplyAsync(SocketGuildUser user, string groupId, IEnumerable<string> selected)
    {
        var group = registry.Feature(user.Guild.Id, f => f.SelfRoles)?.Groups.FirstOrDefault(g => g.Id == groupId);
        if (group == null) return null;

        // Solo cuentan los roles del grupo: así nadie puede pedir uno ajeno al panel.
        var available = registry.Roles(user.Guild, group.Roles);
        var wanted = selected.Take(Limit(group)).ToHashSet();
        var add = available.Where(r => wanted.Contains(r.Id.ToString()) && !user.Roles.Contains(r)).ToList<IRole>();
        var remove = available.Where(r => !wanted.Contains(r.Id.ToString()) && user.Roles.Contains(r)).ToList<IRole>();

        if (remove.Count > 0) await user.RemoveRolesAsync(remove);
        if (add.Count > 0) await user.AddRolesAsync(add);
        return (add, remove);
    }

    private static int Limit(SelfRoleGroup group) => group.Max <= 0 ? group.Roles.Count : Math.Min(group.Max, group.Roles.Count);
}
