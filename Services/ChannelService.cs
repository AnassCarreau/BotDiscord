using Discord;
using Discord.WebSocket;
using DiscordServerSetup.Models;

namespace DiscordServerSetup.Services;

public class ChannelService
{
    private readonly Dictionary<string, IRole> _roles;
    private readonly Dictionary<string, ICategoryChannel> _categories = new();

    public ChannelService(Dictionary<string, IRole>? roles = null)
    {
        _roles = roles ?? new Dictionary<string, IRole>();
    }

    public void SetRoles(Dictionary<string, IRole> roles)
    {
        _roles.Clear();
        foreach (var kvp in roles)
        {
            _roles[kvp.Key] = kvp.Value;
        }
    }

    public async Task<(int categories, int channels, int skipped, int errors)> CreateChannelsAsync(
        SocketGuild guild,
        List<CategoryConfig> categories)
    {
        Console.WriteLine("\n════════════════════════════════════════════");
        Console.WriteLine("       📁 CREANDO CANALES");
        Console.WriteLine("════════════════════════════════════════════\n");

        int categoriesCreated = 0, channelsCreated = 0, skipped = 0, errors = 0;

        // Mapear roles existentes si no están
        if (!_roles.Any())
        {
            foreach (var role in guild.Roles)
            {
                _roles[role.Name] = role;
            }
        }

        var validCategories = categories
            .Where(c => !string.IsNullOrEmpty(c.Name) && !c.Name.StartsWith("_"))
            .OrderBy(c => c.Position)
            .ToList();

        foreach (var categoryConfig in validCategories)
        {
            try
            {
                // Buscar o crear categoría
                ICategoryChannel? category = guild.CategoryChannels.FirstOrDefault(c => c.Name == categoryConfig.Name);

                if (category == null)
                {
                    category = await guild.CreateCategoryChannelAsync(categoryConfig.Name, props =>
                    {
                        props.Position = categoryConfig.Position;
                    });

                    // Aplicar permisos a la categoría
                    if (categoryConfig.Permissions?.Any() == true)
                    {
                        await ApplyPermissionsAsync(category, categoryConfig.Permissions, guild);
                    }

                    Console.WriteLine($"\n  📁 Categoría creada: {categoryConfig.Name}");
                    categoriesCreated++;
                }
                else
                {
                    Console.WriteLine($"\n  📁 Categoría existente: {categoryConfig.Name}");
                }

                _categories[categoryConfig.Name] = category;
                await Task.Delay(300);

                // Crear canales
                if (categoryConfig.Channels == null) continue;

                foreach (var channelConfig in categoryConfig.Channels.OrderBy(c => c.Position))
                {
                    try
                    {
                        var result = await CreateChannelAsync(guild, category, channelConfig);

                        if (result == CreateResult.Created)
                            channelsCreated++;
                        else if (result == CreateResult.Skipped)
                            skipped++;
                        else
                            errors++;

                        await Task.Delay(350);
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"      ❌ Error en {channelConfig.Name}: {ex.Message}");
                        errors++;
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"  ❌ Error en categoría {categoryConfig.Name}: {ex.Message}");
                errors++;
            }
        }

        Console.WriteLine($"\n📊 Resumen de canales:");
        Console.WriteLine($"   📁 Categorías: {categoriesCreated}");
        Console.WriteLine($"   📝 Canales: {channelsCreated}");
        Console.WriteLine($"   ⏭️  Existentes: {skipped}");
        Console.WriteLine($"   ❌ Errores: {errors}");

        return (categoriesCreated, channelsCreated, skipped, errors);
    }

    private enum CreateResult { Created, Skipped, Error }

    private async Task<CreateResult> CreateChannelAsync(
        SocketGuild guild,
        ICategoryChannel category,
        ChannelConfig config)
    {
        // Verificar si existe
        var channelName = config.Name.ToLower().Replace(" ", "-");
        var existingChannel = guild.Channels.FirstOrDefault(c =>
            c.Name.Equals(channelName, StringComparison.OrdinalIgnoreCase) ||
            c.Name.Equals(config.Name, StringComparison.OrdinalIgnoreCase));

        if (existingChannel != null)
        {
            Console.WriteLine($"      ⏭️  Ya existe: {config.Name}");
            return CreateResult.Skipped;
        }

        IGuildChannel newChannel;
        var channelType = config.Type?.ToLower() ?? "text";

        switch (channelType)
        {
            case "voice":
                newChannel = await guild.CreateVoiceChannelAsync(config.Name, props =>
                {
                    props.CategoryId = category.Id;
                    props.Position = config.Position;
                    if (config.UserLimit.HasValue)
                        props.UserLimit = config.UserLimit.Value;
                    if (config.Bitrate.HasValue)
                        props.Bitrate = config.Bitrate.Value;
                });
                Console.WriteLine($"      🔊 Creado: {config.Name}");
                break;

            case "stage":
                newChannel = await guild.CreateStageChannelAsync(config.Name, props =>
                {
                    props.CategoryId = category.Id;
                    props.Position = config.Position;
                });
                Console.WriteLine($"      🎙️  Creado: {config.Name}");
                break;

            case "forum":
                newChannel = await guild.CreateForumChannelAsync(config.Name, props =>
                {
                    props.CategoryId = category.Id;
                    props.Position = config.Position;
                    if (!string.IsNullOrEmpty(config.Topic))
                        props.Topic = config.Topic;
                });
                Console.WriteLine($"      💬 Creado (forum): {config.Name}");
                break;

            case "announcement":
            case "news":
                var newsChannel = await guild.CreateTextChannelAsync(config.Name, props =>
                {
                    props.CategoryId = category.Id;
                    props.Position = config.Position;
                    if (!string.IsNullOrEmpty(config.Topic))
                        props.Topic = config.Topic;
                });

                try
                {
                    await newsChannel.ModifyAsync(p => p.ChannelType = ChannelType.News);
                }
                catch
                {
                    // Si falla la conversión a News, lo dejamos como texto
                }

                newChannel = newsChannel;
                Console.WriteLine($"      📢 Creado: {config.Name}");
                break;

            default: // text
                newChannel = await guild.CreateTextChannelAsync(config.Name, props =>
                {
                    props.CategoryId = category.Id;
                    props.Position = config.Position;
                    if (!string.IsNullOrEmpty(config.Topic))
                        props.Topic = config.Topic;
                    if (config.Slowmode.HasValue)
                        props.SlowModeInterval = config.Slowmode.Value;
                    if (config.Nsfw.HasValue)
                        props.IsNsfw = config.Nsfw.Value;
                });
                Console.WriteLine($"      #  Creado: {config.Name}");
                break;
        }

        // Aplicar permisos
        if (config.Permissions?.Any() == true)
        {
            await ApplyPermissionsAsync(newChannel, config.Permissions, guild);
        }

        return CreateResult.Created;
    }

    private async Task ApplyPermissionsAsync(
        IGuildChannel channel,
        List<PermissionOverwriteConfig> permissions,
        SocketGuild guild)
    {
        foreach (var perm in permissions)
        {
            try
            {
                IRole? role = null;

                if (perm.Target.ToLower() == "everyone" || perm.Target == "@everyone")
                {
                    role = guild.EveryoneRole;
                }
                else if (_roles.TryGetValue(perm.Target, out var cachedRole))
                {
                    role = cachedRole;
                }
                else
                {
                    role = guild.Roles.FirstOrDefault(r => r.Name == perm.Target);
                }

                if (role == null) continue;

                var allow = BuildPermissionValue(perm.Allow);
                var deny = BuildPermissionValue(perm.Deny);

                await channel.AddPermissionOverwriteAsync(role, new OverwritePermissions(allow, deny));
            }
            catch
            {
                // Ignorar errores de permisos individuales
            }
        }
    }

    private static ulong BuildPermissionValue(List<string>? permissions)
    {
        if (permissions == null || !permissions.Any()) return 0;

        ulong value = 0;
        var permMap = new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase)
        {
            ["ViewChannel"] = 1L << 10,
            ["SendMessages"] = 1L << 11,
            ["SendMessagesInThreads"] = 1L << 38,
            ["CreatePublicThreads"] = 1L << 35,
            ["CreatePrivateThreads"] = 1L << 36,
            ["EmbedLinks"] = 1L << 14,
            ["AttachFiles"] = 1L << 15,
            ["AddReactions"] = 1L << 6,
            ["UseExternalEmojis"] = 1L << 18,
            ["UseExternalStickers"] = 1L << 37,
            ["MentionEveryone"] = 1L << 17,
            ["ManageMessages"] = 1L << 13,
            ["ManageThreads"] = 1L << 34,
            ["ReadMessageHistory"] = 1L << 16,
            ["SendTTSMessages"] = 1L << 12,
            ["UseApplicationCommands"] = 1L << 31,
            ["ManageChannel"] = 1L << 4,
            ["ManagePermissions"] = 1L << 28,
            ["ManageWebhooks"] = 1L << 29,
            ["CreateInstantInvite"] = 1L << 0,
            ["Connect"] = 1L << 20,
            ["Speak"] = 1L << 21,
            ["Stream"] = 1L << 9,
            ["MuteMembers"] = 1L << 22,
            ["DeafenMembers"] = 1L << 23,
            ["MoveMembers"] = 1L << 24,
            ["UseVAD"] = 1L << 25,
            ["PrioritySpeaker"] = 1L << 8,
            ["RequestToSpeak"] = 1L << 32,
            ["SendPolls"] = 1L << 49,
            ["UseSoundboard"] = 1L << 42,
            ["UseExternalSounds"] = 1L << 45,
            ["SendVoiceMessages"] = 1L << 46,
        };

        foreach (var p in permissions)
        {
            if (permMap.TryGetValue(p, out var v))
                value |= v;
        }

        return value;
    }

    public async Task<int> DeleteAllChannelsAsync(SocketGuild guild)
    {
        Console.WriteLine("\n🗑️ Eliminando canales...\n");

        var deleted = 0;
        var channelsToDelete = guild.Channels.ToList();

        foreach (var channel in channelsToDelete)
        {
            try
            {
                var name = channel.Name;
                await channel.DeleteAsync();
                Console.WriteLine($"  🗑️ Eliminado: {name}");
                deleted++;
                await Task.Delay(350);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"  ⚠️  No se pudo eliminar {channel.Name}: {ex.Message}");
            }
        }

        return deleted;
    }
}