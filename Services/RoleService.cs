using Discord;
using Discord.WebSocket;
using DiscordServerSetup.Models;

namespace DiscordServerSetup.Services;

public class RoleService
{
    private readonly Dictionary<string, IRole> _createdRoles = new();

    public Dictionary<string, IRole> CreatedRoles => _createdRoles;

    public async Task<(int created, int skipped, int errors)> CreateRolesAsync(SocketGuild guild, List<RoleConfig> roles)
    {
        Console.WriteLine("\n════════════════════════════════════════════");
        Console.WriteLine("       🎭 CREANDO ROLES");
        Console.WriteLine("════════════════════════════════════════════\n");

        int created = 0, skipped = 0, errors = 0;

        // Filtrar comentarios y ordenar por posición
        var validRoles = roles
            .Where(r => !string.IsNullOrEmpty(r.Name) && !r.Name.StartsWith("_"))
            .OrderByDescending(r => r.Position)
            .ToList();

        foreach (var roleConfig in validRoles)
        {
            try
            {
                var existingRole = guild.Roles.FirstOrDefault(r => r.Name == roleConfig.Name);

                if (existingRole != null)
                {
                    Console.WriteLine($"  ⏭️  Ya existe: {roleConfig.Name}");
                    _createdRoles[roleConfig.Name] = existingRole;
                    skipped++;
                    continue;
                }

                var newRole = await guild.CreateRoleAsync(
                    name: roleConfig.Name,
                    permissions: roleConfig.GetGuildPermissions(),
                    color: roleConfig.GetDiscordColor(),
                    isHoisted: roleConfig.Hoist,
                    isMentionable: roleConfig.Mentionable
                );

                _createdRoles[roleConfig.Name] = newRole;

                var category = !string.IsNullOrEmpty(roleConfig.Category) ? $" [{roleConfig.Category}]" : "";
                Console.WriteLine($"  ✅ Creado: {roleConfig.Name}{category}");
                created++;

                await Task.Delay(350);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"  ❌ Error en {roleConfig.Name}: {ex.Message}");
                errors++;
            }
        }

        // Intentar reordenar roles
        await TryReorderRolesAsync(guild, validRoles);

        Console.WriteLine($"\n📊 Resumen de roles:");
        Console.WriteLine($"   ✅ Creados: {created}");
        Console.WriteLine($"   ⏭️  Existentes: {skipped}");
        Console.WriteLine($"   ❌ Errores: {errors}");

        return (created, skipped, errors);
    }

    private async Task TryReorderRolesAsync(SocketGuild guild, List<RoleConfig> roles)
    {
        try
        {
            Console.WriteLine("\n🔄 Reordenando roles...");

            var reorderList = new List<ReorderRoleProperties>();

            foreach (var roleConfig in roles)
            {
                if (_createdRoles.TryGetValue(roleConfig.Name, out var role))
                {
                    reorderList.Add(new ReorderRoleProperties(role.Id, roleConfig.Position));
                }
            }

            if (reorderList.Any())
            {
                await guild.ReorderRolesAsync(reorderList);
                Console.WriteLine("  ✅ Roles reordenados");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  ⚠️  No se pudieron reordenar (normal si no tienes permisos): {ex.Message}");
        }
    }

    public async Task<int> DeleteAllRolesAsync(SocketGuild guild)
    {
        Console.WriteLine("\n🗑️ Eliminando roles...\n");

        var deleted = 0;
        var rolesToDelete = guild.Roles
            .Where(r => !r.IsManaged &&
                       r.Name != "@everyone" &&
                       r.Position < guild.CurrentUser.Hierarchy)
            .OrderBy(r => r.Position)
            .ToList();

        foreach (var role in rolesToDelete)
        {
            try
            {
                var name = role.Name;
                await role.DeleteAsync();
                Console.WriteLine($"  🗑️ Eliminado: {name}");
                deleted++;
                await Task.Delay(350);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"  ⚠️  No se pudo eliminar {role.Name}: {ex.Message}");
            }
        }

        return deleted;
    }
}