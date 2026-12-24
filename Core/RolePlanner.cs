namespace DiscordServerSetup.Core;

public enum RoleSlot
{
    /// <summary>Rol normal de la plantilla (niveles, regiones, avisos...).</summary>
    Member,
    /// <summary>Rol que ya existía en el servidor.</summary>
    Existing,
    /// <summary>Rol propio de un bot externo.</summary>
    ExternalBot,
    /// <summary>Rol de staff de la plantilla.</summary>
    Staff
}

public readonly record struct PlannedRole(ulong Id, int CurrentPosition, RoleSlot Slot, int TemplateOrder);

/// <summary>
/// Ordena los roles por debajo del rol del bot (Discord rechaza cualquier otra cosa):
/// miembros &lt; existentes &lt; bots externos &lt; staff. Así los bots externos pueden repartir roles
/// de miembro, pero nunca actuar sobre el staff.
/// </summary>
public static class RolePlanner
{
    public static List<(ulong Id, int Position)> Plan(IEnumerable<PlannedRole> movable)
    {
        var ordered = movable
            .OrderBy(r => r.Slot)
            .ThenBy(r => r.Slot is RoleSlot.Member or RoleSlot.Staff ? r.TemplateOrder : r.CurrentPosition)
            .ThenBy(r => r.Id)
            .ToList();

        var plan = ordered.Select((r, i) => (r.Id, Position: i + 1)).ToList();
        var alreadyOrdered = ordered.Select((r, i) => r.CurrentPosition == i + 1).All(same => same);
        return alreadyOrdered ? [] : plan;
    }
}
