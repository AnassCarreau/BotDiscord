using DiscordServerSetup.Models;

namespace DiscordServerSetup.Core;

public readonly record struct MergedOverwrite(string Target, bool IsEveryone, ulong Allow, ulong Deny);

/// <summary>
/// Calcula los permisos finales de un canal: los de su categoría, corregidos por los suyos propios.
/// Se envían en la misma petición que crea el canal, así nunca llega a existir con permisos abiertos.
/// </summary>
public static class PermissionMerger
{
    public static List<MergedOverwrite> Merge(
        IEnumerable<PermissionOverwriteConfig> category,
        IEnumerable<PermissionOverwriteConfig>? channel = null)
    {
        var result = new Dictionary<string, MergedOverwrite>();
        foreach (var entry in category.Concat(channel ?? []))
        {
            var key = entry.IsEveryone ? "@everyone" : entry.Target;
            var allow = PermissionParser.Parse(entry.Allow);
            var deny = PermissionParser.Parse(entry.Deny);
            result.TryGetValue(key, out var previous);
            result[key] = new MergedOverwrite(
                key,
                entry.IsEveryone,
                (previous.Allow & ~deny) | allow,
                (previous.Deny & ~allow) | deny);
        }
        return result.Values.Where(o => o.Allow != 0 || o.Deny != 0).ToList();
    }
}
