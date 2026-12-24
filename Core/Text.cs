using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Discord;

namespace DiscordServerSetup.Core;

/// <summary>Utilidades de texto: nombres, colores, duraciones y marcadores.</summary>
public static partial class Text
{
    /// <summary>
    /// Forma canónica de un nombre de canal o rol para compararlo con lo que devuelve Discord,
    /// que pasa a minúsculas, cambia espacios por guiones y a veces descarta el selector de variante de los emojis.
    /// </summary>
    public static string Normalize(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (var c in name.Normalize(NormalizationForm.FormC).Trim().ToLowerInvariant())
        {
            if (c is '\uFE0F' or '\uFE0E') continue;
            if (char.IsWhiteSpace(c) || c == '-')
            {
                if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
                continue;
            }
            sb.Append(c);
        }
        return sb.ToString().TrimEnd('-');
    }

    public static bool TryParseColor(string? hex, out Color color)
    {
        color = Color.Default;
        var digits = hex?.TrimStart('#');
        if (digits?.Length != 6 ||
            !uint.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var raw))
            return false;
        color = new Color(raw);
        return true;
    }

    /// <summary>Lee duraciones como "30m", "2h", "1d12h" o "1 semana".</summary>
    public static bool TryParseDuration(string? input, out TimeSpan duration)
    {
        duration = TimeSpan.Zero;
        var text = input?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(text)) return false;

        var matches = DurationPart().Matches(text);
        if (matches.Count == 0 || matches.Sum(m => m.Length) != text.Length) return false;

        double seconds = 0;
        foreach (Match m in matches)
        {
            var unit = m.Groups["u"].Value;
            var factor = unit switch
            {
                _ when unit.StartsWith("sem") || unit == "w" => 604_800,
                _ when unit.StartsWith('d') => 86_400,
                _ when unit.StartsWith('h') => 3_600,
                _ when unit.StartsWith('m') => 60,
                _ => 1
            };
            seconds += int.Parse(m.Groups["n"].Value) * (double)factor;
        }

        if (seconds is <= 0 or > 31_536_000) return false;
        duration = TimeSpan.FromSeconds(seconds);
        return true;
    }

    [GeneratedRegex(@"\s*(?<n>\d{1,6})\s*(?<u>semanas?|sem|w|d[ií]as?|d|horas?|h|minutos?|min|m|segundos?|seg|s)(?![a-zí])\s*")]
    private static partial Regex DurationPart();

    /// <summary>Sustituye marcadores {clave}. Solo hace una pasada: un valor que contenga llaves no se vuelve a expandir.</summary>
    public static string Fill(string template, params (string Key, string Value)[] values) =>
        Placeholder().Replace(template, m =>
        {
            foreach (var (key, value) in values)
                if (key == m.Groups[1].Value) return value;
            return m.Value;
        });

    [GeneratedRegex(@"\{(\w+)\}")]
    private static partial Regex Placeholder();

    public static string Truncate(string? text, int max) =>
        string.IsNullOrEmpty(text) || text.Length <= max ? text ?? "" : text[..(max - 1)] + "…";

    public static IEmote? ParseEmote(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return Emote.TryParse(value, out var custom) ? custom : new Emoji(value);
    }

    public static string Number(long value) => value.ToString("N0", SpanishNumbers);

    private static readonly NumberFormatInfo SpanishNumbers = new()
    {
        NumberGroupSeparator = ".",
        NumberDecimalSeparator = ",",
        NumberDecimalDigits = 0
    };
}
