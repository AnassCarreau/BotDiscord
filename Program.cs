using Discord;
using Discord.WebSocket;
using DiscordServerSetup.Models;
using DiscordServerSetup.Services;
using Newtonsoft.Json;

namespace DiscordServerSetup;

class Program
{
    private static DiscordSocketClient _client = null!;
    private static AppConfig _config = null!;
    private static RoleService _roleService = null!;
    private static ChannelService _channelService = null!;
    private static WelcomeService _welcomeService = null!;
    private static AutoModService _autoModService = null!;

    static async Task Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        PrintHeader();

        // Cargar configuración
        _config = LoadConfig();
        if (_config == null || string.IsNullOrEmpty(_config.Token))
        {
            Console.WriteLine("❌ Error: Configura el archivo Config/config.json");
            CreateExampleConfig();
            return;
        }

        // Inicializar servicios
        _roleService = new RoleService();
        _channelService = new ChannelService();
        _welcomeService = new WelcomeService();
        _autoModService = new AutoModService();

        // Configurar cliente
        var socketConfig = new DiscordSocketConfig
        {
            GatewayIntents = GatewayIntents.Guilds | GatewayIntents.GuildMembers,
            AlwaysDownloadUsers = true,
            LogLevel = LogSeverity.Info
        };

        _client = new DiscordSocketClient(socketConfig);
        _client.Log += LogAsync;
        _client.Ready += ReadyAsync;

        Console.WriteLine("🔌 Conectando a Discord...\n");

        try
        {
            await _client.LoginAsync(TokenType.Bot, _config.Token);
            await _client.StartAsync();
            await Task.Delay(-1);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"❌ Error de conexión: {ex.Message}");
        }
    }

    static void PrintHeader()
    {
        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.WriteLine("╔══════════════════════════════════════════════════════════════╗");
        Console.WriteLine("║         DISCORD SERVER SETUP - v3.0 (2025)                   ║");
        Console.WriteLine("║              Ejecutar una vez y listo                        ║");
        Console.WriteLine("╚══════════════════════════════════════════════════════════════╝");
        Console.ResetColor();
        Console.WriteLine();
    }

    static Task LogAsync(LogMessage log)
    {
        var color = log.Severity switch
        {
            LogSeverity.Critical or LogSeverity.Error => ConsoleColor.Red,
            LogSeverity.Warning => ConsoleColor.Yellow,
            LogSeverity.Info => ConsoleColor.White,
            _ => ConsoleColor.Gray
        };

        Console.ForegroundColor = color;
        Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {log.Message}");
        Console.ResetColor();
        return Task.CompletedTask;
    }

    static async Task ReadyAsync()
    {
        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine($"\n✅ Bot conectado como: {_client.CurrentUser.Username}");
        Console.ResetColor();

        var guild = _client.GetGuild(_config.GuildId);
        if (guild == null)
        {
            Console.WriteLine($"❌ No se encontró el servidor con ID: {_config.GuildId}");
            return;
        }

        Console.WriteLine($"🏠 Servidor: {guild.Name}");
        Console.WriteLine($"   👥 Miembros: {guild.MemberCount}");
        Console.WriteLine($"   📁 Canales: {guild.Channels.Count}");
        Console.WriteLine($"   🎭 Roles: {guild.Roles.Count}");
        Console.WriteLine($"   💎 Boost Level: {guild.PremiumTier}");

        await ShowMenuAsync(guild);
    }

    static async Task ShowMenuAsync(SocketGuild guild)
    {
        while (true)
        {
            Console.WriteLine();
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine("╔═══════════════════════════════════════════════╗");
            Console.WriteLine("║              MENÚ PRINCIPAL                   ║");
            Console.WriteLine("╠═══════════════════════════════════════════════╣");
            Console.WriteLine("║  1. 🚀 Crear TODO (roles + canales + embeds)  ║");
            Console.WriteLine("║  2. 🎭 Solo crear roles                       ║");
            Console.WriteLine("║  3. 📁 Solo crear canales                     ║");
            Console.WriteLine("║  4. 📝 Enviar embeds de bienvenida            ║");
            Console.WriteLine("║  5. 🛡️  Configurar AutoMod                     ║");
            Console.WriteLine("║  6. 👁️  Ver estructura actual                  ║");
            Console.WriteLine("║  7. 📤 Exportar estructura                    ║");
            Console.WriteLine("║  ─────────────────────────────────────────────║");
            Console.WriteLine("║  8. ⚠️  Eliminar canales                       ║");
            Console.WriteLine("║  9. ⚠️  Eliminar roles                         ║");
            Console.WriteLine("║  0. 🚪 Salir                                  ║");
            Console.WriteLine("╚═══════════════════════════════════════════════╝");
            Console.ResetColor();
            Console.Write("\n👉 Opción: ");

            var input = Console.ReadLine()?.Trim();

            try
            {
                switch (input)
                {
                    case "1":
                        await CreateEverythingAsync(guild);
                        break;
                    case "2":
                        await CreateRolesOnlyAsync(guild);
                        break;
                    case "3":
                        await CreateChannelsOnlyAsync(guild);
                        break;
                    case "4":
                        await _welcomeService.SendAllEmbedsAsync(guild);
                        break;
                    case "5":
                        await _autoModService.SetupAutoModRulesAsync(guild);
                        break;
                    case "6":
                        ShowCurrentStructure(guild);
                        break;
                    case "7":
                        await ExportStructureAsync(guild);
                        break;
                    case "8":
                        await DeleteChannelsWithConfirmAsync(guild);
                        break;
                    case "9":
                        await DeleteRolesWithConfirmAsync(guild);
                        break;
                    case "0":
                        Console.WriteLine("\n👋 ¡Configuración completada! Ya puedes cerrar.");
                        Environment.Exit(0);
                        break;
                    default:
                        Console.WriteLine("❌ Opción no válida");
                        break;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Error: {ex.Message}");
            }

            // Refrescar guild después de operaciones
            guild = _client.GetGuild(_config.GuildId);
        }
    }

    static async Task CreateEverythingAsync(SocketGuild guild)
    {
        Console.WriteLine("\n🚀 Iniciando configuración completa...");

        // 1. Crear roles
        var rolesData = LoadRoles();
        if (rolesData?.Roles != null)
        {
            await _roleService.CreateRolesAsync(guild, rolesData.Roles);
        }

        await Task.Delay(2000);
        guild = _client.GetGuild(_config.GuildId);

        // 2. Actualizar roles en ChannelService
        foreach (var role in guild.Roles)
        {
            if (!_roleService.CreatedRoles.ContainsKey(role.Name))
            {
                _roleService.CreatedRoles[role.Name] = role;
            }
        }
        _channelService.SetRoles(_roleService.CreatedRoles);

        // 3. Crear canales
        var channelsData = LoadChannels();
        if (channelsData?.Categories != null)
        {
            await _channelService.CreateChannelsAsync(guild, channelsData.Categories);
        }

        await Task.Delay(2000);
        guild = _client.GetGuild(_config.GuildId);

        // 4. Enviar embeds
        await _welcomeService.SendAllEmbedsAsync(guild);

        // 5. Configurar AutoMod
        await _autoModService.SetupAutoModRulesAsync(guild);

        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine("\n════════════════════════════════════════════");
        Console.WriteLine("   ✅ ¡CONFIGURACIÓN COMPLETA TERMINADA!");
        Console.WriteLine("════════════════════════════════════════════");
        Console.ResetColor();
        Console.WriteLine("\n📋 Próximos pasos:");
        Console.WriteLine("   1. Configura Carl-bot para reaction roles");
        Console.WriteLine("   2. Configura Arcane para niveles");
        Console.WriteLine("   3. Configura UnbelievaBoat para economía");
        Console.WriteLine("   4. Invita los demás bots necesarios");
    }

    static async Task CreateRolesOnlyAsync(SocketGuild guild)
    {
        var rolesData = LoadRoles();
        if (rolesData?.Roles == null)
        {
            Console.WriteLine("❌ No se encontró Data/roles.json");
            return;
        }

        await _roleService.CreateRolesAsync(guild, rolesData.Roles);
    }

    static async Task CreateChannelsOnlyAsync(SocketGuild guild)
    {
        var channelsData = LoadChannels();
        if (channelsData?.Categories == null)
        {
            Console.WriteLine("❌ No se encontró Data/channels.json");
            return;
        }

        // Mapear roles existentes
        foreach (var role in guild.Roles)
        {
            _roleService.CreatedRoles[role.Name] = role;
        }
        _channelService.SetRoles(_roleService.CreatedRoles);

        await _channelService.CreateChannelsAsync(guild, channelsData.Categories);
    }

    static void ShowCurrentStructure(SocketGuild guild)
    {
        Console.WriteLine($"\n════════════════════════════════════════════");
        Console.WriteLine($"   📊 ESTRUCTURA DE: {guild.Name}");
        Console.WriteLine("════════════════════════════════════════════\n");

        // Estadísticas
        Console.WriteLine($"📈 Estadísticas:");
        Console.WriteLine($"   Miembros: {guild.MemberCount}");
        Console.WriteLine($"   Roles: {guild.Roles.Count}");
        Console.WriteLine($"   Canales: {guild.Channels.Count}");
        Console.WriteLine($"   Emojis: {guild.Emotes.Count}");
        Console.WriteLine($"   Boost Level: {guild.PremiumTier}");
        Console.WriteLine($"   Boosters: {guild.PremiumSubscriptionCount}");

        // Roles
        Console.WriteLine("\n🎭 ROLES (primeros 25):");
        foreach (var role in guild.Roles.OrderByDescending(r => r.Position).Take(25))
        {
            if (role.Name == "@everyone") continue;
            var managed = role.IsManaged ? " [BOT]" : "";
            var color = role.Color.RawValue > 0 ? $" #{role.Color.RawValue:X6}" : "";
            Console.WriteLine($"   [{role.Position:D2}] {role.Name}{managed}{color}");
        }

        if (guild.Roles.Count > 26)
            Console.WriteLine($"   ... y {guild.Roles.Count - 26} roles más");

        // Canales
        Console.WriteLine("\n📂 CANALES:");

        // Sin categoría
        var uncategorized = guild.Channels
            .Where(c => c is INestedChannel nc && nc.CategoryId == null && c is not ICategoryChannel)
            .OrderBy(c => c.Position);

        if (uncategorized.Any())
        {
            Console.WriteLine("   📁 [Sin categoría]");
            foreach (var ch in uncategorized)
            {
                var icon = GetChannelIcon(ch);
                Console.WriteLine($"      {icon} {ch.Name}");
            }
        }

        // Con categoría
        foreach (var category in guild.CategoryChannels.OrderBy(c => c.Position))
        {
            Console.WriteLine($"   📁 {category.Name}");

            var channels = guild.Channels
                .OfType<INestedChannel>()
                .Where(c => c.CategoryId == category.Id)
                .OrderBy(c => c.Position);

            foreach (var ch in channels)
            {
                var icon = GetChannelIcon(ch as IGuildChannel);
                Console.WriteLine($"      {icon} {ch.Name}");
            }
        }
    }

    static string GetChannelIcon(IGuildChannel? channel) => channel switch
    {
        IStageChannel => "🎙️",
        IVoiceChannel => "🔊",
        IForumChannel => "💬",
        INewsChannel => "📢",
        _ => "#"
    };

    static async Task ExportStructureAsync(SocketGuild guild)
    {
        Console.WriteLine("\n📤 Exportando estructura...\n");

        var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");

        // Exportar roles
        var rolesExport = new
        {
            Roles = guild.Roles
                .Where(r => r.Name != "@everyone" && !r.IsManaged)
                .OrderByDescending(r => r.Position)
                .Select(r => new
                {
                    r.Name,
                    Color = $"#{r.Color.RawValue:X6}",
                    Hoist = r.IsHoisted,
                    Mentionable = r.IsMentionable,
                    r.Position,
                    Category = "Exported"
                })
        };

        var rolesJson = JsonConvert.SerializeObject(rolesExport, Formatting.Indented);
        var rolesFile = $"export_roles_{timestamp}.json";
        await File.WriteAllTextAsync(rolesFile, rolesJson);
        Console.WriteLine($"  ✅ Roles exportados: {rolesFile}");

        // Exportar canales
        var channelsExport = new
        {
            Categories = guild.CategoryChannels
                .OrderBy(c => c.Position)
                .Select(cat => new
                {
                    cat.Name,
                    cat.Position,
                    Channels = guild.Channels
                        .OfType<INestedChannel>()
                        .Where(c => c.CategoryId == cat.Id)
                        .OrderBy(c => c.Position)
                        .Select(c => new
                        {
                            c.Name,
                            Type = GetChannelType(c as IGuildChannel),
                            c.Position
                        })
                })
        };

        var channelsJson = JsonConvert.SerializeObject(channelsExport, Formatting.Indented);
        var channelsFile = $"export_channels_{timestamp}.json";
        await File.WriteAllTextAsync(channelsFile, channelsJson);
        Console.WriteLine($"  ✅ Canales exportados: {channelsFile}");

        Console.WriteLine($"\n✅ Exportación completada");
    }

    static string GetChannelType(IGuildChannel? channel) => channel switch
    {
        IStageChannel => "stage",
        IVoiceChannel => "voice",
        IForumChannel => "forum",
        INewsChannel => "announcement",
        _ => "text"
    };

    static async Task DeleteChannelsWithConfirmAsync(SocketGuild guild)
    {
        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine("\n⚠️  ADVERTENCIA: Esto eliminará TODOS los canales del servidor.");
        Console.Write("    Escribe 'ELIMINAR CANALES' para confirmar: ");
        Console.ResetColor();

        if (Console.ReadLine() != "ELIMINAR CANALES")
        {
            Console.WriteLine("❌ Operación cancelada");
            return;
        }

        var deleted = await _channelService.DeleteAllChannelsAsync(guild);
        Console.WriteLine($"\n✅ {deleted} canales eliminados");
    }

    static async Task DeleteRolesWithConfirmAsync(SocketGuild guild)
    {
        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine("\n⚠️  ADVERTENCIA: Esto eliminará TODOS los roles que pueda eliminar.");
        Console.Write("    Escribe 'ELIMINAR ROLES' para confirmar: ");
        Console.ResetColor();

        if (Console.ReadLine() != "ELIMINAR ROLES")
        {
            Console.WriteLine("❌ Operación cancelada");
            return;
        }

        var deleted = await _roleService.DeleteAllRolesAsync(guild);
        Console.WriteLine($"\n✅ {deleted} roles eliminados");
    }

    #region File Loaders

    static AppConfig LoadConfig()
    {
        var paths = new[] { "Config/config.json", "config.json" };

        foreach (var path in paths)
        {
            if (File.Exists(path))
            {
                try
                {
                    var json = File.ReadAllText(path);
                    return JsonConvert.DeserializeObject<AppConfig>(json) ?? new AppConfig();
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"❌ Error leyendo {path}: {ex.Message}");
                }
            }
        }

        return new AppConfig();
    }

    static void CreateExampleConfig()
    {
        var example = new AppConfig
        {
            Token = "TU_TOKEN_AQUI",
            GuildId = 123456789012345678,
            Settings = new AppSettings()
        };

        try
        {
            Directory.CreateDirectory("Config");
            var json = JsonConvert.SerializeObject(example, Formatting.Indented);
            File.WriteAllText("Config/config.json", json);
            Console.WriteLine("\n📝 Archivo Config/config.json creado.");
            Console.WriteLine("   Edítalo con tu token y Guild ID.");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"❌ Error creando config: {ex.Message}");
        }
    }

    static RolesData? LoadRoles()
    {
        var paths = new[] { "Data/roles.json", "roles.json" };

        foreach (var path in paths)
        {
            if (File.Exists(path))
            {
                try
                {
                    var json = File.ReadAllText(path);
                    return JsonConvert.DeserializeObject<RolesData>(json);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"❌ Error leyendo {path}: {ex.Message}");
                }
            }
        }

        Console.WriteLine("⚠️  No se encontró archivo de roles");
        return null;
    }

    static ChannelsData? LoadChannels()
    {
        var paths = new[] { "Data/channels.json", "channels.json" };

        foreach (var path in paths)
        {
            if (File.Exists(path))
            {
                try
                {
                    var json = File.ReadAllText(path);
                    return JsonConvert.DeserializeObject<ChannelsData>(json);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"❌ Error leyendo {path}: {ex.Message}");
                }
            }
        }

        Console.WriteLine("⚠️  No se encontró archivo de canales");
        return null;
    }

    #endregion
}