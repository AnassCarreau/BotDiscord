using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using DiscordServerSetup.Core;
using DiscordServerSetup.Features;
using DiscordServerSetup.Models;
using DiscordServerSetup.Services;
using DiscordServerSetup.Storage;

namespace DiscordServerSetup.Modules;

public class TicketsModule(TicketsFeature tickets, Database db) : GuildModule
{
    [ComponentInteraction("ticket:open:*")]
    public async Task Open(string typeId)
    {
        await DeferAsync(ephemeral: true);
        await ReplyPrivateAsync(await tickets.OpenAsync(Member, typeId));
    }

    [ComponentInteraction("ticket:close")]
    public async Task Close()
    {
        if (await FindAsync() == null) return;
        await RespondAsync("¿Seguro? El equipo conservará una transcripción y el canal se borrará.", ephemeral: true,
            components: new ComponentBuilder().WithButton("Sí, cerrar", "ticket:confirm", ButtonStyle.Danger).Build());
    }

    [ComponentInteraction("ticket:confirm")]
    public async Task Confirm()
    {
        if (await FindAsync() is not { } ticket) return;
        await RespondAsync("🔒 Cerrando…", ephemeral: true);
        await tickets.CloseAsync((SocketTextChannel)Context.Channel, ticket, Member);
    }

    private async Task<Ticket?> FindAsync()
    {
        var ticket = db.GetTicketByChannel(Context.Channel.Id);
        if (ticket is not { IsOpen: true }) await ReplyPrivateAsync("Este ticket ya está cerrado.");
        else if (!tickets.CanClose(Member, ticket)) await ReplyPrivateAsync("Solo puede cerrarlo quien lo abrió o el equipo.");
        else return ticket;
        return null;
    }
}

[Group("sala", "Controla tu sala de voz")]
[RequireTempVoice]
public class TempVoiceModule(TempVoiceFeature voice) : GuildModule
{
    [SlashCommand("nombre", "Cambia el nombre de tu sala")]
    public Task Rename([Summary("nombre"), MaxLength(100)] string nombre) =>
        ChangeAsync(c => c.ModifyAsync(p => p.Name = nombre), "✏️ Nombre cambiado.");

    [SlashCommand("limite", "Cuánta gente cabe (0 = sin límite)")]
    public Task Limit([Summary("personas"), MinValue(0), MaxValue(99)] int personas) =>
        ChangeAsync(c => c.ModifyAsync(p => p.UserLimit = personas), "👥 Límite cambiado.");

    [SlashCommand("bloquear", "Nadie más puede entrar")]
    public Task Lock() => ChangeAsync(c => SetConnectAsync(c, false), "🔒 Sala bloqueada.");

    [SlashCommand("abrir", "Cualquiera puede entrar")]
    public Task Unlock() => ChangeAsync(c => SetConnectAsync(c, true), "🔓 Sala abierta.");

    [SlashCommand("expulsar", "Saca a alguien de tu sala y le impide volver")]
    public Task Kick([Summary("miembro")] SocketGuildUser miembro) => ChangeAsync(async c =>
    {
        await c.AddPermissionOverwriteAsync(miembro, new OverwritePermissions(connect: PermValue.Deny));
        if (miembro.VoiceChannel?.Id == c.Id) await miembro.ModifyAsync(m => m.Channel = null);
    }, $"👢 {miembro.Mention} fuera.", miembro.Id == Context.User.Id ? "No puedes expulsarte a ti mismo." : null);

    [SlashCommand("reclamar", "Quédate con la sala si su dueño se ha ido")]
    public Task Claim() => ReplyPrivateAsync(voice.Claim(Member));

    /// <summary>Quien ya está dentro no se ve afectado: Discord solo comprueba Conectar al entrar.</summary>
    private static async Task SetConnectAsync(SocketVoiceChannel channel, bool open)
    {
        var overwrites = channel.PermissionOverwrites.Where(o => o.TargetType == PermissionTarget.Role).ToList();
        var everyone = channel.Guild.EveryoneRole.Id;
        if (!open && overwrites.All(o => o.TargetId != everyone))
            overwrites.Add(new Overwrite(everyone, PermissionTarget.Role, OverwritePermissions.InheritAll));
        foreach (var overwrite in overwrites)
        {
            // Donde el rol no ve el canal, abrir la sala no debe darle acceso.
            if (overwrite.Permissions.ViewChannel == PermValue.Deny) continue;
            if (channel.Guild.GetRole(overwrite.TargetId) is { } role)
                await channel.AddPermissionOverwriteAsync(role, overwrite.Permissions.Modify(connect: open ? PermValue.Allow : PermValue.Deny));
        }
    }

    private async Task ChangeAsync(Func<SocketVoiceChannel, Task> change, string done, string? reject = null)
    {
        if (reject != null) { await ReplyPrivateAsync(reject); return; }
        if (voice.OwnedRoom(Member) is not { } room) { await ReplyPrivateAsync("Tienes que estar en una sala temporal tuya."); return; }
        await DeferAsync(ephemeral: true);
        await change(room);
        await ReplyPrivateAsync(done);
    }
}

public class ConfessionModal : IModal
{
    public string Title => "Confesión anónima";

    [InputLabel("¿Qué quieres confesar?")]
    [ModalTextInput("text", TextInputStyle.Paragraph, "Nadie sabrá que has sido tú", maxLength: 2000)]
    public string Content { get; set; } = "";
}

public class ConfessionsModule(ConfessionsFeature confessions) : GuildModule
{
    [RequireConfessions, SlashCommand("confesar", "Publica una confesión anónima")]
    public Task Command() => RespondWithModalAsync<ConfessionModal>("confess:send");

    [RequireConfessions, ComponentInteraction("confess:open")]
    public Task Open() => RespondWithModalAsync<ConfessionModal>("confess:send");

    [RequireConfessions, ModalInteraction("confess:send")]
    public async Task Send(ConfessionModal modal)
    {
        await DeferAsync(ephemeral: true);
        await ReplyPrivateAsync(await confessions.SubmitAsync(Member, modal.Content));
    }
}

[Group("cumple", "Cumpleaños")]
[RequireBirthdays]
public class BirthdaysModule(Database db) : GuildModule
{
    [SlashCommand("guardar", "Guarda tu cumpleaños para que te felicitemos")]
    public async Task Save([Summary("dia"), MinValue(1), MaxValue(31)] int dia, [Summary("mes"), MinValue(1), MaxValue(12)] int mes)
    {
        if (dia > DateTime.DaysInMonth(2024, mes)) { await ReplyPrivateAsync("Esa fecha no existe."); return; }   // 2024 fue bisiesto
        db.SetBirthday(Context.Guild.Id, Member.Id, dia, mes);
        await ReplyPrivateAsync($"🎂 Guardado: {dia:00}/{mes:00}.");
    }

    [SlashCommand("borrar", "Borra tu cumpleaños")]
    public Task Delete() => ReplyPrivateAsync(db.RemoveBirthday(Context.Guild.Id, Member.Id) ? "🗑️ Borrado." : "No tenías ninguno guardado.");

    [SlashCommand("proximos", "Los próximos cumpleaños del servidor")]
    public async Task Upcoming()
    {
        var today = DateTime.UtcNow.Date;
        var next = db.GetBirthdays(Context.Guild.Id)
            .Select(b => (b.UserId, b.Day, b.Month, Date: NextDate(b.Day, b.Month, today)))
            .OrderBy(b => b.Date).Take(10).ToList();
        await RespondAsync(embed: new EmbedBuilder().WithTitle("🎂 Próximos cumpleaños").WithColor(Embeds.Attention)
            .WithDescription(next.Count == 0 ? "Nadie ha guardado el suyo. Usa /cumple guardar."
                : string.Join('\n', next.Select(b => $"**{b.Day:00}/{b.Month:00}** — {MentionUtils.MentionUser(b.UserId)}"))).Build());
    }

    private static DateTime NextDate(int day, int month, DateTime today)
    {
        var date = new DateTime(today.Year, month, Math.Min(day, DateTime.DaysInMonth(today.Year, month)));
        return date < today ? date.AddYears(1) : date;
    }
}

[Group("sorteo", "Organiza sorteos")]
[DefaultMemberPermissions(GuildPermission.ManageEvents)]
[RequireUserPermission(GuildPermission.ManageEvents)]
[RequireGiveaways]
public class GiveawaysModule(GiveawaysFeature giveaways, Database db) : GuildModule
{
    [SlashCommand("crear", "Publica un sorteo que se resuelve solo")]
    public async Task Create([Summary("premio"), MaxLength(200)] string premio,
        [Summary("duracion", "Por ejemplo: 30m, 12h, 3d o 1d12h")] string duracion,
        [Summary("ganadores"), MinValue(1), MaxValue(20)] int ganadores = 1)
    {
        if (!Text.TryParseDuration(duracion, out var length) || length < TimeSpan.FromMinutes(1) || length > TimeSpan.FromDays(60))
        {
            await ReplyPrivateAsync("La duración no es válida. Usa entre 1 minuto y 60 días, por ejemplo `30m`, `12h` o `3d`.");
            return;
        }
        await DeferAsync(ephemeral: true);
        await ReplyPrivateAsync(await giveaways.CreateAsync(Member, premio, length, ganadores));
    }

    [SlashCommand("terminar", "Cierra un sorteo ahora mismo")]
    public async Task End([Summary("numero")] int numero)
    {
        await DeferAsync(ephemeral: true);
        await ReplyPrivateAsync(db.GetGiveaway(Context.Guild.Id, numero) is not { } giveaway ? "No existe ese sorteo."
            : await giveaways.FinishAsync(giveaway) ? "✅ Sorteo cerrado." : "Ese sorteo ya había terminado.");
    }

    [SlashCommand("repetir", "Elige nuevos ganadores de un sorteo terminado")]
    public async Task Reroll([Summary("numero")] int numero)
    {
        await DeferAsync(ephemeral: true);
        await ReplyPrivateAsync(await giveaways.RerollAsync(Context.Guild, numero));
    }
}

/// <summary>Aparte de /sorteo: participar no exige permisos.</summary>
public class GiveawayEntryModule(Database db) : GuildModule
{
    [ComponentInteraction("giveaway:*")]
    public async Task Toggle(long id)
    {
        if (db.ToggleEntry(Context.Guild.Id, id, Member.Id) is not { } entry)
        {
            await ReplyPrivateAsync("Este sorteo ya ha terminado.");
            return;
        }
        await ReplyPrivateAsync(entry.Joined ? "🎉 ¡Estás dentro! Pulsa otra vez para salir." : "Has salido del sorteo.");
        if (db.GetGiveaway(Context.Guild.Id, id) is { } giveaway && Context.Interaction is SocketMessageComponent component)
            await component.Message.ModifyAsync(m => m.Embed = GiveawaysFeature.Announcement(giveaway, entry.Entries));
    }
}

public class HelpModule(GuildRegistry registry) : GuildModule
{
    [SlashCommand("ayuda", "Qué puede hacer el bot en este servidor")]
    public async Task Help()
    {
        if (registry.Template(Context.Guild.Id) is not { } template)
        {
            await ReplyPrivateAsync("Este servidor aún no está montado. Un administrador puede usar **/servidor crear**.");
            return;
        }

        var f = template.Features;
        var embed = new EmbedBuilder().WithTitle($"{template.Emoji} Ayuda").WithColor(Embeds.ColorOf(template));
        void Section(object? feature, string title, string text) { if (feature != null) embed.AddField(title, text); }
        Section(f.SelfRoles, "🎭 Roles", $"Elígelos en {Mention(f.SelfRoles?.Channel)}");
        Section(f.Levels, "📈 Niveles", "/nivel · /ranking");
        Section(f.Economy, $"{f.Economy?.Symbol} Economía", "/saldo · /diario · /trabajar · /crimen · /pagar · /tienda · /ruleta · /tragaperras · /ricos");
        Section(f.TempVoice, "🔊 Tu sala de voz", $"Entra en {Mention(f.TempVoice?.HubChannel)} y usa /sala");
        Section(f.Tickets, "🎫 Soporte", $"Abre un ticket en {Mention(f.Tickets?.Channel)}");
        Section(f.Confessions, "🕵️ Confesiones", "/confesar");
        Section(f.Birthdays, "🎂 Cumpleaños", "/cumple guardar · /cumple proximos");
        Section(f.Suggestions, "💡 Sugerencias", $"Publícalas en {Mention(f.Suggestions?.ForumChannel)}");
        if (Member.GuildPermissions.ManageEvents) Section(f.Giveaways, "🎁 Sorteos", "/sorteo crear · /sorteo terminar · /sorteo repetir");
        if (Member.GuildPermissions.ModerateMembers) embed.AddField("🛡️ Moderación", "/aviso · /silenciar · /expulsar · /ban · /limpiar · /cerrar-canal · /abrir-canal");
        if (Member.GuildPermissions.Administrator) embed.AddField("⚙️ Administración", "/servidor estado · /servidor reparar · /servidor clonar · /servidor exportar");
        await RespondAsync(embed: embed.Build(), ephemeral: true);

        string Mention(string? name) => registry.Channel<SocketGuildChannel>(Context.Guild, name) is { } c ? $"<#{c.Id}>" : name ?? "";
    }

    [SlashCommand("encuesta", "Crea una encuesta nativa de Discord")]
    [DefaultMemberPermissions(GuildPermission.ManageMessages)]
    [RequireUserPermission(GuildPermission.ManageMessages)]
    public async Task Poll([Summary("pregunta"), MaxLength(300)] string pregunta,
        [Summary("opciones", "Separadas por comas (entre 2 y 10)")] string opciones,
        [Summary("horas"), MinValue(1), MaxValue(768)] int horas = 24, [Summary("varias", "Permitir varias respuestas")] bool varias = false)
    {
        var answers = opciones.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (answers.Length is < 2 or > 10 || answers.Any(a => a.Length > 55))
        {
            await ReplyPrivateAsync("Escribe entre 2 y 10 opciones separadas por comas, de 55 caracteres como máximo.");
            return;
        }
        await RespondAsync(poll: new PollProperties
        {
            Question = new PollMediaProperties { Text = pregunta },
            Answers = answers.Select(a => new PollMediaProperties { Text = a }).ToList(),
            Duration = (uint)horas,
            AllowMultiselect = varias,
            LayoutType = PollLayout.Default
        });
    }
}
