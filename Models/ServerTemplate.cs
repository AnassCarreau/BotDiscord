using Newtonsoft.Json;

namespace DiscordServerSetup.Models;

/// <summary>
/// Plantilla completa de un servidor: carpeta <c>Templates/&lt;id&gt;/</c> con template.json, roles.json y channels.json.
/// </summary>
public class ServerTemplate
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Emoji { get; set; } = "🏠";
    public string Color { get; set; } = "#5865F2";
    public string TimeZone { get; set; } = "Europe/Madrid";
    public ServerSettingsConfig Server { get; set; } = new();
    public FeaturesConfig Features { get; set; } = new();

    /// <summary>Bots externos recomendados (claves de Data/bots.json) y los canales a los que darles acceso.</summary>
    public List<ExternalBotConfig> Bots { get; set; } = new();

    /// <summary>Canal del equipo donde se publica el instalador de bots externos.</summary>
    public string? BotsChannel { get; set; }

    [JsonIgnore] public List<RoleConfig> Roles { get; set; } = new();
    [JsonIgnore] public List<CategoryConfig> Categories { get; set; } = new();

    [JsonIgnore]
    public IEnumerable<ChannelConfig> AllChannels => Categories.SelectMany(c => c.Channels);

    [JsonIgnore]
    public TimeZoneInfo Zone => TimeZoneInfo.FindSystemTimeZoneById(TimeZone);
}

public class ServerSettingsConfig
{
    public bool Community { get; set; } = true;
    public string Locale { get; set; } = "es-ES";
    public string VerificationLevel { get; set; } = "Medium";
    public string RulesChannel { get; set; } = "";
    public string UpdatesChannel { get; set; } = "";
    public string? AfkChannel { get; set; }
    public int AfkTimeoutSeconds { get; set; } = 900;

    /// <summary>Rol que recibe el dueño del servidor.</summary>
    public string? OwnerRole { get; set; }

    /// <summary>Rol que reciben los bots externos al entrar.</summary>
    public string? BotRole { get; set; }

    /// <summary>Rol que silencia. Quien lo tenga tampoco puede publicar a través del bot.</summary>
    public string? MutedRole { get; set; }

    /// <summary>Permisos de @everyone. Null = no se tocan.</summary>
    public List<string>? EveryonePermissions { get; set; }

    public WelcomeScreenConfig? WelcomeScreen { get; set; }
}

public class WelcomeScreenConfig
{
    public string Description { get; set; } = "";
    public List<WelcomeScreenChannelConfig> Channels { get; set; } = new();
}

public class WelcomeScreenChannelConfig
{
    public string Channel { get; set; } = "";
    public string Description { get; set; } = "";
    public string Emoji { get; set; } = "";
}

public class ExternalBotConfig
{
    public string Id { get; set; } = "";

    /// <summary>Canales de la plantilla donde el bot podrá leer y escribir en cuanto entre.</summary>
    public List<string> Channels { get; set; } = new();
}
