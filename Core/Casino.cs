using System.Security.Cryptography;

namespace DiscordServerSetup.Core;

/// <summary>Reglas de los juegos de azar. El azar entra por parámetro para poder probarlas.</summary>
public static class Casino
{
    public static readonly string[] Symbols = ["🍒", "🍋", "🍇", "🔔", "💎", "7️⃣"];

    public enum Bet { Rojo, Negro, Verde }

    /// <summary>Tres iguales pagan ×10 y dos iguales ×1,5. Devuelve a los jugadores el 90 % de lo apostado.</summary>
    public static long SlotsPayout(int a, int b, int c, long stake) =>
        a == b && b == c ? stake * 10 :
        a == b || b == c || a == c ? stake * 3 / 2 : 0;

    /// <summary>Ruleta europea: rojo y negro pagan ×2; el 0 (verde), ×36.</summary>
    public static long RoulettePayout(int number, Bet bet, long stake) =>
        ColorOf(number) != bet ? 0 : bet == Bet.Verde ? stake * 36 : stake * 2;

    private static readonly HashSet<int> Red = [1, 3, 5, 7, 9, 12, 14, 16, 18, 19, 21, 23, 25, 27, 30, 32, 34, 36];

    public static Bet ColorOf(int number) => number == 0 ? Bet.Verde : Red.Contains(number) ? Bet.Rojo : Bet.Negro;

    public static int Roll(int exclusiveMax) => RandomNumberGenerator.GetInt32(exclusiveMax);

    public static int Between(int min, int max) => RandomNumberGenerator.GetInt32(min, max + 1);

    /// <summary>Elige ganadores distintos al azar.</summary>
    public static List<ulong> Draw(IEnumerable<ulong> entries, int winners)
    {
        var pool = entries.Distinct().ToArray();
        RandomNumberGenerator.Shuffle(pool.AsSpan());
        return pool.Take(winners).ToList();
    }
}
