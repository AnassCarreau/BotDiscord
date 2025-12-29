using Discord;
using Discord.WebSocket;

namespace DiscordServerSetup.Services;

public class AutoModService
{
    public async Task SetupAutoModRulesAsync(SocketGuild guild)
    {
        Console.WriteLine("\n════════════════════════════════════════════");
        Console.WriteLine("       🛡️ CONFIGURANDO AUTOMOD");
        Console.WriteLine("════════════════════════════════════════════\n");

        var logChannel = guild.TextChannels.FirstOrDefault(c =>
            c.Name.Contains("automod") || c.Name.Contains("mod-log") || c.Name.Contains("logs"));

        try
        {
            // Regla 1: Bloquear palabras prohibidas
            await CreateKeywordRuleAsync(guild, logChannel);

            // Regla 2: Anti-spam
            await CreateSpamRuleAsync(guild, logChannel);

            // Regla 3: Bloquear links de Discord no autorizados
            await CreateInviteBlockRuleAsync(guild, logChannel);

            Console.WriteLine("\n✅ AutoMod configurado correctamente");
            Console.WriteLine("ℹ️  Puedes ajustar las reglas en Server Settings → AutoMod");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"\n⚠️  Error configurando AutoMod: {ex.Message}");
            Console.WriteLine("ℹ️  Configúralo manualmente en Server Settings → AutoMod");
        }
    }

    private async Task CreateKeywordRuleAsync(SocketGuild guild, ITextChannel? logChannel)
    {
        try
        {
            var existingRules = await guild.GetAutoModRulesAsync();
            if (existingRules.Any(r => r.Name == "Filtro de Palabras"))
            {
                Console.WriteLine("  ⏭️  Regla 'Filtro de Palabras' ya existe");
                return;
            }

            var actions = new List<AutoModRuleActionProperties>
            {
                new AutoModRuleActionProperties
                {
                    Type = AutoModActionType.BlockMessage,
                    CustomMessage = "⚠️ Tu mensaje fue bloqueado por contenido inapropiado."
                }
            };

            if (logChannel != null)
            {
                actions.Add(new AutoModRuleActionProperties
                {
                    Type = AutoModActionType.SendAlertMessage,
                    ChannelId = logChannel.Id
                });
            }

            await guild.CreateAutoModRuleAsync(props =>
            {
                props.Name = "Filtro de Palabras";
                props.EventType = AutoModEventType.MessageSend;
                props.TriggerType = AutoModTriggerType.Keyword;
                props.KeywordFilter = new[]
                {
                    "*idiota*", "*imbecil*", "*estupido*",
                    "free nitro", "discord.gg/free",
                    "*http*grab*", "*token*grab*"
                };
                props.Actions = actions.ToArray();
                props.Enabled = true;
            });

            Console.WriteLine("  ✅ Regla 'Filtro de Palabras' creada");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  ⚠️  No se pudo crear regla de palabras: {ex.Message}");
        }
    }

    private async Task CreateSpamRuleAsync(SocketGuild guild, ITextChannel? logChannel)
    {
        try
        {
            var existingRules = await guild.GetAutoModRulesAsync();
            if (existingRules.Any(r => r.Name == "Anti-Spam"))
            {
                Console.WriteLine("  ⏭️  Regla 'Anti-Spam' ya existe");
                return;
            }

            var actions = new List<AutoModRuleActionProperties>
            {
                new AutoModRuleActionProperties
                {
                    Type = AutoModActionType.BlockMessage
                },
                new AutoModRuleActionProperties
                {
                    Type = AutoModActionType.Timeout,
                    TimeoutDuration = TimeSpan.FromMinutes(5)
                }
            };

            if (logChannel != null)
            {
                actions.Add(new AutoModRuleActionProperties
                {
                    Type = AutoModActionType.SendAlertMessage,
                    ChannelId = logChannel.Id
                });
            }

            await guild.CreateAutoModRuleAsync(props =>
            {
                props.Name = "Anti-Spam";
                props.EventType = AutoModEventType.MessageSend;
                props.TriggerType = AutoModTriggerType.Spam;
                props.Actions = actions.ToArray();
                props.Enabled = true;
            });

            Console.WriteLine("  ✅ Regla 'Anti-Spam' creada");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  ⚠️  No se pudo crear regla anti-spam: {ex.Message}");
        }
    }

    private async Task CreateInviteBlockRuleAsync(SocketGuild guild, ITextChannel? logChannel)
    {
        try
        {
            var existingRules = await guild.GetAutoModRulesAsync();
            if (existingRules.Any(r => r.Name == "Bloquear Invitaciones"))
            {
                Console.WriteLine("  ⏭️  Regla 'Bloquear Invitaciones' ya existe");
                return;
            }

            var actions = new List<AutoModRuleActionProperties>
            {
                new AutoModRuleActionProperties
                {
                    Type = AutoModActionType.BlockMessage,
                    CustomMessage = "⚠️ No se permiten enlaces de invitación a otros servidores."
                }
            };

            if (logChannel != null)
            {
                actions.Add(new AutoModRuleActionProperties
                {
                    Type = AutoModActionType.SendAlertMessage,
                    ChannelId = logChannel.Id
                });
            }

            await guild.CreateAutoModRuleAsync(props =>
            {
                props.Name = "Bloquear Invitaciones";
                props.EventType = AutoModEventType.MessageSend;
                props.TriggerType = AutoModTriggerType.Keyword;
                props.RegexPatterns = new[]
                {
                    @"discord\.gg\/[a-zA-Z0-9]+",
                    @"discord\.com\/invite\/[a-zA-Z0-9]+",
                    @"discordapp\.com\/invite\/[a-zA-Z0-9]+"
                };
                props.Actions = actions.ToArray();
                props.Enabled = true;
            });

            Console.WriteLine("  ✅ Regla 'Bloquear Invitaciones' creada");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  ⚠️  No se pudo crear regla de invitaciones: {ex.Message}");
        }
    }
}