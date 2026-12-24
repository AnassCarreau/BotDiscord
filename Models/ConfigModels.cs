namespace DiscordServerSetup.Models;

/// <summary>Configuración del bot. Cada valor se puede sustituir con una variable de entorno.</summary>
public class AppConfig
{
    /// <summary>Token del bot (variable DISCORD_TOKEN).</summary>
    public string Token { get; set; } = "";

    /// <summary>Servidor que se monta solo al arrancar (variable DISCORD_GUILD_ID). 0 = ninguno en concreto.</summary>
    public ulong GuildId { get; set; }

    /// <summary>Plantilla que se aplica al montar (variable BOT_TEMPLATE).</summary>
    public string Template { get; set; } = "barrio";

    public AppSettings Settings { get; set; } = new();
}

public class AppSettings
{
    /// <summary>
    /// Monta automáticamente cualquier servidor recién creado al que se invite el bot (variable BOT_AUTO_SETUP).
    /// Los servidores con contenido nunca se tocan sin que un administrador use /servidor crear.
    /// </summary>
    public bool AutoSetupNewGuilds { get; set; } = true;

    /// <summary>En un servidor recién creado, borra los canales "general" vacíos que crea Discord.</summary>
    public bool RemoveDefaultChannels { get; set; } = true;

    /// <summary>Activa en el portal de Discord los permisos de gateway que el bot necesita.</summary>
    public bool EnableIntentsAutomatically { get; set; } = true;

    /// <summary>Ruta de la base de datos SQLite (variable BOT_DB_PATH).</summary>
    public string DatabasePath { get; set; } = "bot-data/bot.db";
}
