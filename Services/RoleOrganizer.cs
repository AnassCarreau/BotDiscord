using Discord;
using Discord.Rest;
using DiscordServerSetup.Core;
using DiscordServerSetup.Models;
using DiscordServerSetup.Storage;

namespace DiscordServerSetup.Services;

/// <summary>Aplica en Discord el orden que calcula <see cref="RolePlanner"/>.</summary>
public class RoleOrganizer(DiscordRestClient rest, Database db)
{
    /// <param name="joinedBot">Si se indica, solo se coloca el rol de ese bot y no se mueve ninguno más.</param>
    /// <returns>Cuántos roles de la plantilla quedan fuera del alcance del bot.</returns>
    public async Task<int> OrganizeAsync(ulong guildId, ServerTemplate template, ulong? joinedBot = null)
    {
        var guild = await rest.GetGuildAsync(guildId);
        var me = await guild.GetCurrentUserAsync();
        var top = me.RoleIds.Select(guild.GetRole).OfType<RestRole>().OrderByDescending(r => r.Position).ThenBy(r => r.Id).First();

        var fromTemplate = new Dictionary<ulong, RoleConfig>();
        foreach (var config in template.Roles)
            if (db.GetResource(guildId, "role", config.Name) is { } id) fromTemplate[id] = config;

        var movable = guild.Roles.Where(r => r.Id != guild.EveryoneRole.Id && RolePlanner.IsBelow((r.Position, r.Id), (top.Position, top.Id))).ToList();
        var roles = movable.Select(r =>
        {
            var known = fromTemplate.TryGetValue(r.Id, out var config);
            var slot = known ? config!.IsStaff ? RoleSlot.Staff : RoleSlot.Member
                : r.Tags?.BotId != null ? RoleSlot.ExternalBot
                : r.Permissions.Administrator ? RoleSlot.ExistingAdmin
                : RoleSlot.Existing;
            return new PlannedRole(r.Id, r.Position, slot, config?.Position ?? 0);
        }).ToList();
        var plan = joinedBot == null
            ? RolePlanner.Plan(roles)
            : RolePlanner.PlaceBot(roles, movable.FirstOrDefault(r => r.Tags?.BotId == joinedBot)?.Id ?? 0);

        if (plan.Count > 0)
            await guild.ReorderRolesAsync(plan.Select(p => new ReorderRoleProperties(p.Id, p.Position)));
        return fromTemplate.Keys.Except(movable.Select(r => r.Id)).Count();
    }
}
