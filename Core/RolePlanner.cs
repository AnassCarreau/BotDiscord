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
    Staff,
    /// <summary>Rol con Administrador que ya existía: los moderadores de la plantilla no deben poder actuar sobre él.</summary>
    ExistingAdmin
}

public readonly record struct PlannedRole(ulong Id, int CurrentPosition, RoleSlot Slot, int TemplateOrder);

/// <summary>
/// Ordena los roles por debajo del rol del bot (Discord rechaza cualquier otra cosa):
/// miembros &lt; existentes &lt; bots externos &lt; staff &lt; administradores que ya existían. Así los bots externos pueden repartir roles
/// de miembro, pero nunca actuar sobre el staff.
/// </summary>
public static class RolePlanner
{
    public static List<(ulong Id, int Position)> Plan(IEnumerable<PlannedRole> movable)
    {
        var ordered = movable
            .OrderBy(r => r.Slot)
            .ThenBy(r => r.Slot is RoleSlot.Member or RoleSlot.Staff ? r.TemplateOrder : r.CurrentPosition)
            .ThenByDescending(r => r.Id)
            .ToList();

        return Changes(ordered);
    }

    /// <summary>Coloca el rol de un bot recién llegado justo debajo del staff, sin mover ningún otro.</summary>
    public static List<(ulong Id, int Position)> PlaceBot(IEnumerable<PlannedRole> movable, ulong botRole)
    {
        var ordered = Current(movable);
        var index = ordered.FindIndex(r => r.Id == botRole);
        if (index < 0) return [];
        var bot = ordered[index];
        ordered.RemoveAt(index);
        var staff = ordered.FindIndex(r => r.Slot is RoleSlot.Staff or RoleSlot.ExistingAdmin);
        ordered.Insert(staff < 0 ? ordered.Count : staff, bot);
        return Changes(ordered);
    }

    private static List<PlannedRole> Current(IEnumerable<PlannedRole> roles) =>
        roles.OrderBy(r => r.CurrentPosition).ThenByDescending(r => r.Id).ToList();

    private static List<(ulong Id, int Position)> Changes(List<PlannedRole> ordered) =>
        ordered.SequenceEqual(Current(ordered)) ? [] : ordered.Select((r, i) => (r.Id, Position: i + 1)).ToList();

    /// <summary>Jerarquía de Discord: dos roles pueden compartir posición, y entonces manda el más antiguo.</summary>
    public static bool IsBelow((int Position, ulong Id) role, (int Position, ulong Id) other) =>
        role.Position < other.Position || role.Position == other.Position && role.Id > other.Id;
}
