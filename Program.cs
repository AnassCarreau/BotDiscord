using System.Runtime.InteropServices;
using DiscordServerSetup.Cli;
using DiscordServerSetup.Core;
using DiscordServerSetup.Models;
using DiscordServerSetup.Services;

namespace DiscordServerSetup;

public static class Program
{
    private const string Usage = """
        Uso: dotnet run -- [comando]

          (sin comando)   Arranca el bot. Monta solos los servidores nuevos y mantiene los módulos en marcha.
          crear           Monta el servidor configurado y termina.
          reparar         Restaura lo que falte o haya cambiado y termina.
          menu            Menú interactivo para el servidor configurado.
          validar         Comprueba todas las plantillas sin conectarse a Discord.
          invitar         Muestra el enlace para añadir el bot a un servidor.
          ayuda           Muestra este texto.

        Configuración: variable DISCORD_TOKEN, o Config/config.json (copia Config/config.example.json).
        """;

    public static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        try
        {
            return await RunAsync(args.FirstOrDefault()?.ToLowerInvariant() ?? "iniciar");
        }
        catch (Exception ex)
        {
            Log.Error("El programa se ha detenido", ex);
            return 1;
        }
    }

    private static async Task<int> RunAsync(string command)
    {
        if (command is "ayuda" or "--help" or "-h")
        {
            Console.WriteLine(Usage);
            return 0;
        }

        var templates = new TemplateStore();
        if (command == "validar") return Validate(templates);
        foreach (var (id, problems) in templates.Invalid) Log.Warn($"Plantilla '{id}' descartada: {string.Join("; ", problems)}");

        var config = ConfigLoader.Load();
        if (string.IsNullOrEmpty(config.Token))
        {
            Log.Error("Falta el token del bot. Define la variable DISCORD_TOKEN o rellena Config/config.json (copia Config/config.example.json).");
            Log.Info("Se consigue en https://discord.com/developers/applications → New Application → Bot → Reset Token.");
            return 2;
        }

        switch (command)
        {
            case "iniciar": return await StartAsync(config, templates);
            case "crear" or "reparar" or "menu" or "invitar":
                await using (var host = new BotHost(config, templates, restOnly: true))
                    return await OneShot.RunAsync(command, host, config, templates);
            default:
                Console.WriteLine($"Comando desconocido: {command}\n\n{Usage}");
                return 2;
        }
    }

    private static int Validate(TemplateStore templates)
    {
        foreach (var t in templates.All.Values)
            Console.WriteLine($"✅ {t.Id,-12} {t.Roles.Count} roles, {t.AllChannels.Count()} canales, {t.Bots.Count} bots externos");
        foreach (var (id, problems) in templates.Invalid)
            Console.WriteLine($"❌ {id}\n{string.Join('\n', problems.Select(p => "     - " + p))}");
        return templates.Invalid.Count == 0 && templates.All.Count > 0 ? 0 : 1;
    }

    private static async Task<int> StartAsync(AppConfig config, TemplateStore templates)
    {
        await using var host = new BotHost(config, templates);
        void Shutdown(PosixSignalContext context)
        {
            context.Cancel = true;
            host.Stop();
        }
        using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, Shutdown);
        using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, Shutdown);
        await host.StartAsync();
        return await host.WaitAsync();
    }
}
