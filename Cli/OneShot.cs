using Discord;
using Discord.Rest;
using DiscordServerSetup.Core;
using DiscordServerSetup.Models;
using DiscordServerSetup.Services;
using Microsoft.Extensions.DependencyInjection;

namespace DiscordServerSetup.Cli;

/// <summary>Comandos que hacen su trabajo por la API REST, sin conectarse al gateway, y terminan.</summary>
public static class OneShot
{
    public static async Task<int> RunAsync(string command, BotHost host, AppConfig config, TemplateStore templates)
    {
        var rest = host.Services.GetRequiredService<DiscordRestClient>();
        rest.Log += Log.FromDiscord;
        await rest.LoginAsync(TokenType.Bot, config.Token);

        if (command == "invitar")
        {
            Console.WriteLine(BotHost.InviteUrl((await rest.GetApplicationInfoAsync()).Id));
            return 0;
        }
        if (config.GuildId == 0)
        {
            Log.Error("Indica el servidor con DISCORD_GUILD_ID o GuildId en Config/config.json.");
            return 2;
        }
        if (templates.Get(config.Template) is not { } template)
        {
            Log.Error($"No existe la plantilla '{config.Template}'. Disponibles: {string.Join(", ", templates.All.Keys)}");
            return 2;
        }

        if (command == "menu")
        {
            await new Menu(rest, host.Services.GetRequiredService<ServerBuilder>(), templates, config.GuildId, template.Id).RunAsync();
            return 0;
        }

        var report = await host.Services.GetRequiredService<GuildSetup>().RunAsync(config.GuildId, template,
            new BuildOptions(Repair: command == "reparar", RemoveDefaultChannels: config.Settings.RemoveDefaultChannels), Log.Info);
        return report.Warnings.Count == 0 ? 0 : 4;
    }
}
