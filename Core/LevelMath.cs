namespace DiscordServerSetup.Core;

/// <summary>Curva de niveles: cada nivel cuesta 5n² + 50n + 100 de experiencia.</summary>
public static class LevelMath
{
    public static long CostOf(int level) => 5L * level * level + 50L * level + 100;

    public static int LevelFor(long xp) => Progress(xp).Level;

    /// <returns>Nivel actual, experiencia dentro del nivel y la que hace falta para el siguiente.</returns>
    public static (int Level, long Current, long Needed) Progress(long xp)
    {
        var level = 0;
        while (xp >= CostOf(level)) xp -= CostOf(level++);
        return (level, xp, CostOf(level));
    }
}
