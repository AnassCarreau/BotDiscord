using Discord;

namespace DiscordServerSetup.Core;

/// <summary>Salida por consola con hora y color. Es seguro llamarla desde varios hilos.</summary>
public static class Log
{
    private static readonly Lock Gate = new();

    public static void Info(string message) => Write(ConsoleColor.White, message);
    public static void Ok(string message) => Write(ConsoleColor.Green, message);
    public static void Warn(string message) => Write(ConsoleColor.Yellow, "⚠️  " + message);
    public static void Error(string message, Exception? ex = null) =>
        Write(ConsoleColor.Red, "❌ " + message + (ex == null ? "" : $" → {ex.GetType().Name}: {ex.Message}"));

    /// <summary>Destino para los mensajes de Discord.Net.</summary>
    public static Task FromDiscord(LogMessage log)
    {
        var text = $"[{log.Source}] {log.Message ?? log.Exception?.Message}";
        switch (log.Severity)
        {
            case LogSeverity.Critical or LogSeverity.Error: Error(text, log.Exception); break;
            case LogSeverity.Warning: Warn(text); break;
            default: Write(ConsoleColor.DarkGray, text); break;
        }
        return Task.CompletedTask;
    }

    /// <summary>
    /// Ejecuta trabajo fuera del hilo del gateway. Un manejador lento o que falla no debe
    /// bloquear la recepción de eventos ni tumbar el proceso.
    /// </summary>
    public static Task Background(string name, Func<Task> work)
    {
        _ = Task.Run(async () =>
        {
            try { await work(); }
            catch (Exception ex) { Error($"Fallo en {name}", ex); }
        });
        return Task.CompletedTask;
    }

    private static void Write(ConsoleColor color, string message)
    {
        lock (Gate)
        {
            Console.ForegroundColor = color;
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {message}");
            Console.ResetColor();
        }
    }
}
