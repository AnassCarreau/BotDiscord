using DiscordServerSetup.Models;
using Newtonsoft.Json;

namespace DiscordServerSetup.Services;

/// <summary>Carga y valida las plantillas de <c>Templates/</c> y el catálogo de bots externos.</summary>
public class TemplateStore
{
    private readonly Dictionary<string, ServerTemplate> _templates = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, ServerTemplate> All => _templates;
    public IReadOnlyDictionary<string, CatalogBot> Bots { get; }

    /// <summary>Plantillas descartadas y el motivo.</summary>
    public IReadOnlyDictionary<string, List<string>> Invalid { get; }

    public TemplateStore(string? root = null)
    {
        root ??= FindRoot();
        Bots = Read<Dictionary<string, CatalogBot>>(Path.Combine(root, "Data", "bots.json"));

        var invalid = new Dictionary<string, List<string>>();
        foreach (var folder in Directory.EnumerateDirectories(Path.Combine(root, "Templates")).Order())
        {
            var id = Path.GetFileName(folder);
            try
            {
                var template = LoadFolder(folder);
                var problems = TemplateValidator.Validate(template, Bots);
                if (problems.Count == 0) _templates[template.Id] = template;
                else invalid[id] = problems;
            }
            catch (Exception ex) when (ex is JsonException or IOException or InvalidDataException)
            {
                invalid[id] = [ex.Message];
            }
        }
        Invalid = invalid;
    }

    public ServerTemplate? Get(string? id) => id != null && _templates.TryGetValue(id, out var t) ? t : null;

    public static ServerTemplate LoadFolder(string folder)
    {
        var template = Read<ServerTemplate>(Path.Combine(folder, "template.json"));
        template.Id = Path.GetFileName(folder);
        // Las entradas sin nombre son separadores con "_comment".
        template.Roles = Read<RolesData>(Path.Combine(folder, "roles.json")).Roles
            .Where(r => !string.IsNullOrWhiteSpace(r.Name)).ToList();
        template.Categories = Read<ChannelsData>(Path.Combine(folder, "channels.json")).Categories
            .OrderBy(c => c.Position).ToList();
        foreach (var category in template.Categories)
            category.Channels = category.Channels.OrderBy(c => c.Position).ToList();
        return template;
    }

    private static T Read<T>(string path) =>
        JsonConvert.DeserializeObject<T>(File.ReadAllText(path), Strict)
        ?? throw new InvalidDataException($"{path} está vacío");

    /// <summary>Una clave mal escrita debe avisar, no ignorarse.</summary>
    private static readonly JsonSerializerSettings Strict = new()
    {
        MissingMemberHandling = MissingMemberHandling.Error,
        Error = (_, e) =>
        {
            if (e.ErrorContext.Member is "_comment") e.ErrorContext.Handled = true;
        }
    };

    /// <summary>Busca la carpeta de datos junto al ejecutable o, en desarrollo, en el directorio actual.</summary>
    private static string FindRoot()
    {
        foreach (var candidate in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            if (Directory.Exists(Path.Combine(candidate, "Templates"))) return candidate;
        throw new DirectoryNotFoundException("No se encuentra la carpeta Templates.");
    }
}
