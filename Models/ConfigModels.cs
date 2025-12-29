namespace DiscordServerSetup.Models;

public class AppConfig
{
    public string Token { get; set; } = "";
    public ulong GuildId { get; set; }
    public AppSettings Settings { get; set; } = new();
}

public class AppSettings
{
    public bool DeleteExistingChannels { get; set; } = false;
    public bool DeleteExistingRoles { get; set; } = false;
    public bool SendWelcomeEmbeds { get; set; } = true;
}