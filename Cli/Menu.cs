using Discord;
using Discord.Rest;
using DiscordServerSetup.Core;
using DiscordServerSetup.Services;

namespace DiscordServerSetup.Cli;

/// <summary>Menú de consola. Usa solo la API REST, así que no necesita mantener la conexión del bot.</summary>
public class Menu(DiscordRestClient rest, ServerBuilder builder, TemplateStore templates, ulong guildId, string templateId)
{
    public async Task RunAsync()
    {
        while (true)
        {
            var guild = await rest.GetGuildAsync(guildId, withCounts: true);
            Console.WriteLine($"""

                🏠 {guild.Name} · plantilla: {templateId}
                  1. 🚀 Crear todo (roles, canales, ajustes y paneles)
                  2. 🔧 Reparar (restaura lo que falte o haya cambiado)
                  3. 🎨 Elegir otra plantilla
                  4. 👁️  Ver la estructura actual
                  5. 📤 Exportar como plantilla
                  6. ⚠️  Eliminar todos los canales
                  7. ⚠️  Eliminar todos los roles
                  8. 🚪 Salir
                """);
            Console.Write("👉 Opción: ");

            var option = Console.ReadLine()?.Trim();
            try
            {
                switch (option)
                {
                    case "1": await BuildAsync(repair: false); break;
                    case "2": await BuildAsync(repair: true); break;
                    case "3": ChooseTemplate(); break;
                    case "4": await ShowAsync(guild); break;
                    case "5": Console.WriteLine($"✅ Exportada en {await TemplateExporter.ExportToFolderAsync(guild, "exports")}"); break;
                    case "6": await DeleteChannelsAsync(guild); break;
                    case "7": await DeleteRolesAsync(guild); break;
                    case "8" or null: return;
                    default: Console.WriteLine("❌ Opción no válida"); break;
                }
            }
            catch (Exception ex) { Log.Error("No se pudo completar", ex); }
        }
    }

    private async Task BuildAsync(bool repair)
    {
        var report = await builder.BuildAsync(guildId, templates.Get(templateId)!, new BuildOptions(Repair: repair), Console.WriteLine);
        foreach (var warning in report.Warnings) Console.WriteLine($"   ⚠️  {warning}");
        if (report.InviteUrl != null) Console.WriteLine($"🔗 Invitación: {report.InviteUrl}");
        Console.WriteLine("ℹ️  Los botones y comandos funcionan mientras el bot esté en marcha: dotnet run");
    }

    private void ChooseTemplate()
    {
        foreach (var t in templates.All.Values) Console.WriteLine($"   {t.Id,-12} {t.Emoji} {t.Description}");
        Console.Write("👉 Plantilla: ");
        var choice = Console.ReadLine()?.Trim();
        if (templates.Get(choice) is { } template) templateId = template.Id;
        else Console.WriteLine("❌ No existe esa plantilla");
    }

    private static async Task ShowAsync(RestGuild guild)
    {
        Console.WriteLine($"\n👥 {guild.ApproximateMemberCount} miembros · 💎 {guild.PremiumTier}\n\n🎭 Roles:");
        foreach (var role in guild.Roles.OrderByDescending(r => r.Position))
            Console.WriteLine($"   [{role.Position:00}] {role.Name}{(role.IsManaged ? " [BOT]" : "")}");

        var channels = await guild.GetChannelsAsync();
        Console.WriteLine("\n📂 Canales:");
        foreach (var category in channels.OfType<RestCategoryChannel>().OrderBy(c => c.Position).Cast<RestCategoryChannel?>().Prepend(null))
        {
            var children = channels.OfType<INestedChannel>().Where(c => c.CategoryId == category?.Id).OrderBy(c => c.Position).ToList();
            if (category == null && children.Count == 0) continue;
            Console.WriteLine($"   📁 {category?.Name ?? "Sin categoría"}");
            foreach (var channel in children)
                Console.WriteLine($"      {channel switch { IStageChannel => "🎙️", IVoiceChannel => "🔊", IForumChannel => "💬", INewsChannel => "📢", _ => "#" }} {channel.Name}");
        }
    }

    private static async Task DeleteChannelsAsync(RestGuild guild)
    {
        if (!Confirm("Esto eliminará TODOS los canales del servidor y sus mensajes.", "ELIMINAR CANALES")) return;
        foreach (var channel in await guild.GetChannelsAsync()) await DeleteAsync(channel, channel.Name);
    }

    private static async Task DeleteRolesAsync(RestGuild guild)
    {
        if (!Confirm("Esto eliminará todos los roles que el bot pueda borrar.", "ELIMINAR ROLES")) return;
        var me = await guild.GetCurrentUserAsync();
        var top = me.RoleIds.Select(guild.GetRole).OrderByDescending(r => r.Position).ThenBy(r => r.Id).First();
        foreach (var role in guild.Roles.Where(r => !r.IsManaged && r.Id != guild.EveryoneRole.Id && RolePlanner.IsBelow((r.Position, r.Id), (top.Position, top.Id))))
            await DeleteAsync(role, role.Name);
    }

    private static async Task DeleteAsync(IDeletable item, string name)
    {
        try
        {
            await item.DeleteAsync();
            Console.WriteLine($"   🗑️ {name}");
        }
        catch (Exception ex) { Console.WriteLine($"   ⚠️  {name}: {ex.Message}"); }
    }

    private static bool Confirm(string warning, string phrase)
    {
        Console.Write($"\n⚠️  {warning}\n    Escribe '{phrase}' para confirmar: ");
        if (Console.ReadLine() == phrase) return true;
        Console.WriteLine("❌ Operación cancelada");
        return false;
    }
}
