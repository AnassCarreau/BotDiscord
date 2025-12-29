using Discord;
using Discord.WebSocket;

namespace DiscordServerSetup.Services;

public class WelcomeService
{
    public async Task SendAllEmbedsAsync(SocketGuild guild)
    {
        Console.WriteLine("\n════════════════════════════════════════════");
        Console.WriteLine("       📝 ENVIANDO EMBEDS");
        Console.WriteLine("════════════════════════════════════════════\n");

        await SendWelcomeEmbedAsync(guild);
        await SendRulesEmbedAsync(guild);
        await SendRolesEmbedAsync(guild);
        await SendVerificationEmbedAsync(guild);
        await SendEconomyEmbedAsync(guild);
        await SendBoosterEmbed(guild);

        Console.WriteLine("\n✅ Todos los embeds enviados");
    }

    private async Task SendWelcomeEmbedAsync(SocketGuild guild)
    {
        var channel = guild.TextChannels.FirstOrDefault(c => c.Name.Contains("bienvenida"));
        if (channel == null) return;

        var rulesChannel = guild.TextChannels.FirstOrDefault(c => c.Name.Contains("normas"));
        var verifyChannel = guild.TextChannels.FirstOrDefault(c => c.Name.Contains("verificacion"));
        var rolesChannel = guild.TextChannels.FirstOrDefault(c => c.Name.Contains("roles") && !c.Name.Contains("ping"));

        var description = "¡Gracias por unirte a nuestra comunidad!\n\n**📋 Pasos para empezar:**\n";

        if (rulesChannel != null)
            description += $"1️⃣ Lee las normas en <#{rulesChannel.Id}>\n";
        if (verifyChannel != null)
            description += $"2️⃣ Verifica tu cuenta en <#{verifyChannel.Id}>\n";
        if (rolesChannel != null)
            description += $"3️⃣ Elige tus roles en <#{rolesChannel.Id}>\n";

        description += "4️⃣ ¡Preséntate y disfruta!\n\n¡Esperamos que la pases genial! 🎉";

        var embed = new EmbedBuilder()
            .WithTitle("👋 ¡Bienvenido al Servidor!")
            .WithDescription(description)
            .WithColor(new Color(88, 101, 242))
            .WithThumbnailUrl(guild.IconUrl ?? "")
            .WithFooter($"Miembros: {guild.MemberCount} | {guild.Name}")
            .WithCurrentTimestamp()
            .Build();

        await channel.SendMessageAsync(embed: embed);
        Console.WriteLine("  ✅ Embed de bienvenida enviado");
    }

    private async Task SendRulesEmbedAsync(SocketGuild guild)
    {
        var channel = guild.TextChannels.FirstOrDefault(c => c.Name.Contains("normas"));
        if (channel == null) return;

        var embed = new EmbedBuilder()
            .WithTitle("📜 Normas del Servidor")
            .WithDescription("Lee y respeta las siguientes normas para mantener una comunidad sana:")
            .WithColor(Color.Gold)
            .AddField("1️⃣ Respeto",
                "Trata a todos con respeto. No se tolera el acoso, discriminación, insultos ni comportamiento tóxico.", false)
            .AddField("2️⃣ No Spam",
                "No hagas spam de mensajes, emojis, menciones, links o contenido repetitivo.", false)
            .AddField("3️⃣ Canales Correctos",
                "Usa cada canal para su propósito. Lee la descripción de cada canal.", false)
            .AddField("4️⃣ No NSFW",
                "No se permite contenido para adultos, gore, violencia explícita o perturbador.", false)
            .AddField("5️⃣ No Publicidad",
                "No hagas publicidad de otros servidores, redes sociales o productos sin permiso del staff.", false)
            .AddField("6️⃣ Privacidad",
                "No compartas información personal tuya ni de otros usuarios.", false)
            .AddField("7️⃣ Idioma",
                "El idioma principal del servidor es español. Respeta esto en los canales públicos.", false)
            .AddField("8️⃣ Staff",
                "Respeta las decisiones del staff. Si tienes problemas, abre un ticket.", false)
            .AddField("⚠️ Sistema de Sanciones",
                "```\n1ª Falta: Advertencia (Warn)\n2ª Falta: Silencio temporal (Mute)\n3ª Falta: Expulsión (Kick)\n4ª Falta: Baneo permanente (Ban)\n```\n*Las faltas graves pueden resultar en ban inmediato.*", false)
            .WithFooter("El desconocimiento de las normas no exime de su cumplimiento.")
            .WithCurrentTimestamp()
            .Build();

        await channel.SendMessageAsync(embed: embed);
        Console.WriteLine("  ✅ Embed de normas enviado");
    }

    private async Task SendRolesEmbedAsync(SocketGuild guild)
    {
        var channel = guild.TextChannels.FirstOrDefault(c =>
            c.Name.Contains("roles") && !c.Name.Contains("ping"));
        if (channel == null) return;

        var embed = new EmbedBuilder()
            .WithTitle("🎭 Selección de Roles")
            .WithDescription("Reacciona a los emojis para obtener roles.\n*Configura esto con Carl-bot o un bot de reaction roles.*")
            .WithColor(Color.Purple)
            .AddField("🔔 Notificaciones",
                "```\n📢 → Anuncios\n🎉 → Eventos\n🎁 → Sorteos\n🆕 → Updates\n🎬 → Movie Night\n🎵 → Music Sessions\n🏆 → Torneos\n```", true)
            .AddField("🎮 Juegos",
                "```\n🎮 → Juegos General\n🔴 → Among Us\n⚽ → FIFA / EA FC\n🧱 → Minecraft\n🎯 → Valorant\n🏆 → LoL\n🔫 → Fortnite\n🚗 → GTA / FiveM\n🎲 → Casino\n```", true)
            .AddField("🎨 Colores (Solo 1)",
                "```\n❤️ Rojo    💙 Azul\n💚 Verde   💛 Amarillo\n💜 Morado  🧡 Naranja\n💗 Rosa    🩵 Cyan\n🤍 Blanco  🖤 Negro\n```", false)
            .WithFooter("Los roles de color son exclusivos - solo puedes tener 1 a la vez")
            .Build();

        await channel.SendMessageAsync(embed: embed);
        Console.WriteLine("  ✅ Embed de roles enviado");
    }

    private async Task SendVerificationEmbedAsync(SocketGuild guild)
    {
        var channel = guild.TextChannels.FirstOrDefault(c => c.Name.Contains("verificacion"));
        if (channel == null) return;

        var embed = new EmbedBuilder()
            .WithTitle("✅ Verificación")
            .WithDescription(
                "Para acceder al servidor completo, necesitas verificarte.\n\n" +
                "**¿Cómo verificarte?**\n" +
                "• Reacciona con ✅ a este mensaje\n" +
                "• O haz click en el botón de verificación\n\n" +
                "**Al verificarte confirmas que:**\n" +
                "✓ Has leído y aceptas las normas\n" +
                "✓ Tienes al menos 13 años\n" +
                "✓ No eres una cuenta de spam o bot\n\n" +
                "*Si tienes problemas para verificarte, contacta al staff.*")
            .WithColor(Color.Green)
            .WithFooter("Sistema de verificación")
            .WithCurrentTimestamp()
            .Build();

        var message = await channel.SendMessageAsync(embed: embed);

        try
        {
            await message.AddReactionAsync(new Emoji("✅"));
        }
        catch { }

        Console.WriteLine("  ✅ Embed de verificación enviado");
    }

    private async Task SendEconomyEmbedAsync(SocketGuild guild)
    {
        var channel = guild.TextChannels.FirstOrDefault(c =>
            c.Name.Contains("economia") || c.Name.Contains("tienda"));
        if (channel == null) return;

        var embed = new EmbedBuilder()
            .WithTitle("💰 Sistema de Economía")
            .WithDescription("¡Gana y gasta monedas en el servidor!")
            .WithColor(Color.Gold)
            .AddField("💵 Cómo ganar monedas",
                "```\n/daily    → Recompensa diaria\n/weekly   → Recompensa semanal\n/work     → Trabajar\n/crime    → Crimen (riesgoso)\n/rob @user → Robar (riesgoso)\n```", false)
            .AddField("🎰 Minijuegos",
                "```\n/slots    → Máquina tragamonedas\n/coinflip → Lanzar moneda\n/roulette → Ruleta\n/blackjack → Blackjack\n```", true)
            .AddField("📊 Información",
                "```\n/balance  → Ver tu saldo\n/leaderboard → Top usuarios\n/shop     → Ver tienda\n/buy      → Comprar item\n```", true)
            .AddField("🛒 Tienda",
                "• 🎨 Rol de Color → 5,000 coins\n" +
                "• ⭐ VIP (7 días) → 25,000 coins\n" +
                "• 🎫 Ticket Sorteo → 2,000 coins\n" +
                "• 📝 Nickname Custom → 10,000 coins", false)
            .WithFooter("Bot de economía: UnbelievaBoat")
            .Build();

        await channel.SendMessageAsync(embed: embed);
        Console.WriteLine("  ✅ Embed de economía enviado");
    }

    private async Task SendBoosterEmbed(SocketGuild guild)
    {
        var channel = guild.TextChannels.FirstOrDefault(c => c.Name.Contains("perks") || c.Name.Contains("booster"));
        if (channel == null) return;

        var embed = new EmbedBuilder()
            .WithTitle("💎 Beneficios de Booster")
            .WithDescription("¡Gracias por apoyar al servidor con Nitro Boost!")
            .WithColor(new Color(244, 127, 255))
            .AddField("✨ Tus Beneficios",
                "• 💎 Rol exclusivo con color único\n" +
                "• 🔮 Acceso al VIP Lounge\n" +
                "• 🎙️ Speaker prioritario en voz\n" +
                "• 📺 Streaming en canales de voz\n" +
                "• 🎁 Doble probabilidad en sorteos\n" +
                "• 💰 Bonus 2x en economía diaria\n" +
                "• 🏷️ Nickname personalizado\n" +
                "• 🎨 Emoji personalizado (1)\n" +
                "• 🔊 Soundboard y sonidos externos", false)
            .AddField("🎯 Mientras tu boost esté activo",
                "El servidor desbloquea mejores perks para todos:\n" +
                "• Más emojis y stickers\n" +
                "• Mejor calidad de audio\n" +
                "• Banner animado\n" +
                "• URL personalizada", false)
            .WithThumbnailUrl("https://discord.com/assets/4a2618502278029ce88ade7626e7aa1d.svg")
            .WithFooter("¡Gracias por tu apoyo! 💜")
            .Build();

        await channel.SendMessageAsync(embed: embed);
        Console.WriteLine("  ✅ Embed de booster enviado");
    }

    public async Task SendCalendarEmbedAsync(SocketGuild guild)
    {
        var channel = guild.TextChannels.FirstOrDefault(c => c.Name.Contains("calendario") || c.Name.Contains("eventos"));
        if (channel == null) return;

        var embed = new EmbedBuilder()
            .WithTitle("📅 Calendario de Eventos")
            .WithDescription("¡No te pierdas ningún evento!")
            .WithColor(Color.Blue)
            .AddField("📆 Eventos Recurrentes",
                "```\n🎮 Game Night    → Viernes 9PM\n🎬 Movie Night   → Sábados 8PM\n❓ Trivia Night  → Domingos 7PM\n🎁 Sorteo Semanal → Domingos 10PM\n```", false)
            .AddField("🎯 Próximos Eventos Especiales",
                "*Pendiente de anunciar...*\n\n" +
                "Usa `/events` para ver más detalles.\n" +
                "Activa el rol @Eventos para notificaciones.", false)
            .WithFooter("Horarios en hora del servidor")
            .WithCurrentTimestamp()
            .Build();

        await channel.SendMessageAsync(embed: embed);
        Console.WriteLine("  ✅ Embed de calendario enviado");
    }
}