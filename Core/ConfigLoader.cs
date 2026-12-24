using DiscordServerSetup.Models;
using Newtonsoft.Json;

namespace DiscordServerSetup.Core;

/// <summary>Lee Config/config.json (opcional) y aplica encima las variables de entorno.</summary>
public static class ConfigLoader
{
    public const string ConfigPath = "Config/config.json";

    public static AppConfig Load(Func<string, string?>? environment = null)
    {
        environment ??= Environment.GetEnvironmentVariable;
        var config = File.Exists(ConfigPath)
            ? JsonConvert.DeserializeObject<AppConfig>(File.ReadAllText(ConfigPath)) ?? new AppConfig()
            : new AppConfig();
        return Apply(config, environment);
    }

    public static AppConfig Apply(AppConfig config, Func<string, string?> environment)
    {
        string? Read(string name) => environment(name) is { Length: > 0 } value ? value.Trim() : null;

        config.Token = Read("DISCORD_TOKEN") ?? config.Token;
        config.Template = Read("BOT_TEMPLATE") ?? config.Template;
        config.Settings.DatabasePath = Read("BOT_DB_PATH") ?? config.Settings.DatabasePath;
        if (Read("DISCORD_GUILD_ID") is { } guild)
            config.GuildId = ulong.TryParse(guild, out var id) ? id : throw new FormatException("DISCORD_GUILD_ID debe ser un número.");
        if (Read("BOT_AUTO_SETUP") is { } auto)
            config.Settings.AutoSetupNewGuilds = bool.TryParse(auto, out var value) ? value : throw new FormatException("BOT_AUTO_SETUP debe ser true o false.");

        if (config.Token == "TU_TOKEN_AQUI") config.Token = "";
        return config;
    }
}
