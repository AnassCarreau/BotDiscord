using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using DiscordServerSetup.Core;
using DiscordServerSetup.Features;
using DiscordServerSetup.Services;
using DiscordServerSetup.Storage;

namespace DiscordServerSetup.Modules;

public class ModerationModule(Database db, LogsFeature logs) : GuildModule
{
    private static readonly TimeSpan MaxTimeout = TimeSpan.FromDays(28);

    [SlashCommand("ban", "Banea a un miembro")]
    [DefaultMemberPermissions(GuildPermission.BanMembers), RequireUserPermission(GuildPermission.BanMembers)]
    public Task Ban([Summary("miembro")] SocketGuildUser miembro, [Summary("motivo"), MaxLength(400)] string motivo,
        [Summary("borrar", "Días de mensajes que borrar"), MinValue(0), MaxValue(7)] int borrar = 0) =>
        ActAsync(miembro, "🔨", "baneado", motivo, () => Context.Guild.BanUserAsync(miembro, (uint)borrar * 86_400, Reason(motivo)));

    [SlashCommand("expulsar", "Expulsa a un miembro")]
    [DefaultMemberPermissions(GuildPermission.KickMembers), RequireUserPermission(GuildPermission.KickMembers)]
    public Task Kick([Summary("miembro")] SocketGuildUser miembro, [Summary("motivo"), MaxLength(400)] string motivo) =>
        ActAsync(miembro, "👢", "expulsado", motivo, () => miembro.KickAsync(options: Reason(motivo)));

    [SlashCommand("silenciar", "Impide hablar a un miembro durante un tiempo")]
    [DefaultMemberPermissions(GuildPermission.ModerateMembers), RequireUserPermission(GuildPermission.ModerateMembers)]
    public async Task Timeout([Summary("miembro")] SocketGuildUser miembro, [Summary("duracion", "Por ejemplo: 10m, 2h o 1d")] string duracion,
        [Summary("motivo"), MaxLength(400)] string motivo)
    {
        if (!Text.TryParseDuration(duracion, out var length) || length > MaxTimeout)
            await ReplyPrivateAsync("La duración no es válida. Usa por ejemplo `10m`, `2h` o `1d` (máximo 28 días).");
        else
            await ActAsync(miembro, "🔇", $"silenciado durante {duracion.Trim()}", motivo, () => miembro.SetTimeOutAsync(length, Reason(motivo)));
    }

    [SlashCommand("quitar-silencio", "Devuelve la voz a un miembro")]
    [DefaultMemberPermissions(GuildPermission.ModerateMembers), RequireUserPermission(GuildPermission.ModerateMembers)]
    public Task RemoveTimeout([Summary("miembro")] SocketGuildUser miembro) =>
        ActAsync(miembro, "🔊", "ya no está silenciado", null, () => miembro.RemoveTimeOutAsync());

    [SlashCommand("limpiar", "Borra los últimos mensajes del canal")]
    [DefaultMemberPermissions(GuildPermission.ManageMessages), RequireUserPermission(ChannelPermission.ManageMessages)]
    public async Task Purge([Summary("cantidad"), MinValue(1), MaxValue(100)] int cantidad,
        [Summary("miembro", "Solo los de este miembro")] SocketGuildUser? miembro = null)
    {
        if (Context.Channel is not SocketTextChannel channel) { await ReplyPrivateAsync("Aquí no se puede."); return; }
        await DeferAsync(ephemeral: true);
        // Discord no permite borrar en bloque mensajes de más de 14 días.
        var limit = DateTimeOffset.UtcNow.AddDays(-14).AddMinutes(5);
        var messages = (await channel.GetMessagesAsync(miembro == null ? cantidad : 100).FlattenAsync())
            .Where(m => m.CreatedAt > limit && !m.IsPinned && (miembro == null || m.Author.Id == miembro.Id)).Take(cantidad).ToList();
        if (messages.Count == 1) await messages[0].DeleteAsync();
        else if (messages.Count > 1) await channel.DeleteMessagesAsync(messages);
        await ReplyPrivateAsync($"🧹 {messages.Count} mensajes borrados. Los fijados y los de más de 14 días se conservan.");
        await logs.WriteAsync(Context.Guild, $"🧹 {Member.Mention} ha borrado {messages.Count} mensajes en {channel.Mention}.");
    }

    [SlashCommand("cerrar-canal", "Nadie puede escribir en este canal")]
    [DefaultMemberPermissions(GuildPermission.ManageChannels), RequireUserPermission(ChannelPermission.ManageChannels)]
    public Task LockChannel() => SetLockAsync(true);

    [SlashCommand("abrir-canal", "Vuelve a permitir escribir en este canal")]
    [DefaultMemberPermissions(GuildPermission.ManageChannels), RequireUserPermission(ChannelPermission.ManageChannels)]
    public Task UnlockChannel() => SetLockAsync(false);

    private async Task SetLockAsync(bool locked)
    {
        if (Context.Channel is not SocketTextChannel channel) { await ReplyPrivateAsync("Aquí no se puede."); return; }
        await DeferAsync();
        var staff = Context.Guild.Roles.Where(r => r.Permissions.ManageMessages).Select(r => r.Id).ToHashSet();
        var targets = channel.PermissionOverwrites.Where(o => o.TargetType == PermissionTarget.Role && !staff.Contains(o.TargetId))
            .ToDictionary(o => o.TargetId, o => o.Permissions);
        targets.TryAdd(Context.Guild.EveryoneRole.Id, OverwritePermissions.InheritAll);

        foreach (var (roleId, current) in targets)
        {
            if (Context.Guild.GetRole(roleId) is not { } role) continue;
            var key = $"{channel.Id}:{roleId}";
            if (locked)
            {
                // Se recuerda el valor anterior: al abrir, un canal de solo lectura debe seguir siéndolo.
                // Si ya hay uno guardado se conserva, pero se cierra igual: /servidor reparar pudo reabrirlo.
                if (db.GetResourceExtra(Context.Guild.Id, "lock", key) == null)
                    db.SetResource(Context.Guild.Id, "lock", key, roleId, current.SendMessages.ToString());
                await channel.AddPermissionOverwriteAsync(role, current.Modify(sendMessages: PermValue.Deny));
            }
            else if (Enum.TryParse<PermValue>(db.GetResourceExtra(Context.Guild.Id, "lock", key), out var previous))
            {
                await channel.AddPermissionOverwriteAsync(role, current.Modify(sendMessages: previous));
                db.RemoveResource(Context.Guild.Id, "lock", key);
            }
        }
        await FollowupAsync(locked ? "🔒 Canal cerrado por el equipo." : "🔓 Canal abierto.");
    }

    [Group("aviso", "Avisos a miembros")]
    [DefaultMemberPermissions(GuildPermission.ModerateMembers)]
    [RequireUserPermission(GuildPermission.ModerateMembers)]
    public class Warnings(GuildRegistry registry, Database db, LogsFeature logs) : GuildModule
    {
        [SlashCommand("poner", "Avisa a un miembro. Al acumularlos se le sanciona")]
        public async Task Add([Summary("miembro")] SocketGuildUser miembro, [Summary("motivo"), MaxLength(400)] string motivo)
        {
            if (Hierarchy.Reject(Member, miembro) is { } reason) { await ReplyPrivateAsync(reason); return; }
            await DeferAsync();
            var count = db.AddWarning(Context.Guild.Id, miembro.Id, Member.Id, motivo);
            var text = $"⚠️ {miembro.Mention} recibe un aviso (lleva **{count}**). Motivo: {Format.Sanitize(motivo)}";

            var action = registry.Feature(Context.Guild.Id, f => f.Moderation)?.WarnActions.FirstOrDefault(a => a.Count == count);
            if (action != null)
            {
                var auto = Audit.Reason(Member, $"{count} avisos acumulados");
                try
                {
                    switch (action.Action)
                    {
                        case "timeout":
                            await miembro.SetTimeOutAsync(TimeSpan.FromMinutes(action.Minutes), auto);
                            text += $"\n🔇 Sanción automática: silencio de {action.Minutes} minutos.";
                            break;
                        case "kick": await miembro.KickAsync(options: auto); text += "\n👢 Sanción automática: expulsión."; break;
                        case "ban": await Context.Guild.BanUserAsync(miembro, 0, auto); text += "\n🔨 Sanción automática: ban."; break;
                    }
                }
                catch (Exception ex)
                {
                    Log.Error("Sanción automática", ex);
                    text += "\n❌ No he podido aplicar la sanción automática.";
                }
            }
            await FollowupAsync(embed: Embeds.Simple(text, Embeds.Attention));
            await logs.WriteAsync(Context.Guild, $"{text}\nModerador: {Member.Mention}", Embeds.Attention);
        }

        [SlashCommand("lista", "Avisos de un miembro")]
        public Task List([Summary("miembro")] SocketGuildUser miembro)
        {
            var warnings = db.GetWarnings(Context.Guild.Id, miembro.Id);
            return RespondAsync(ephemeral: true, embed: Embeds.Simple(warnings.Count == 0 ? $"{miembro.Mention} no tiene avisos."
                : $"Avisos de {miembro.Mention}:\n" + string.Join('\n', warnings.Select(w =>
                    $"`#{w.Id}` <t:{w.At}:d> por {MentionUtils.MentionUser(w.ModeratorId)}: {Format.Sanitize(Text.Truncate(w.Reason, 120))}"))));
        }

        [SlashCommand("quitar", "Elimina un aviso por su número")]
        public Task Remove([Summary("numero")] int numero) =>
            ReplyPrivateAsync(db.RemoveWarning(Context.Guild.Id, numero) ? "✅ Aviso eliminado." : "No existe ese aviso.");
    }

    private async Task ActAsync(SocketGuildUser target, string icon, string what, string? reason, Func<Task> action)
    {
        if (Hierarchy.Reject(Member, target) is { } rejected) { await ReplyPrivateAsync(rejected); return; }
        await DeferAsync();
        await action();
        var text = $"{icon} {target.Mention} (`{target.Username}`) {what}." + (reason == null ? "" : $" Motivo: {Format.Sanitize(reason)}");
        await FollowupAsync(embed: Embeds.Simple(text, Embeds.Attention));
        await logs.WriteAsync(Context.Guild, $"{text}\nModerador: {Member.Mention}", Embeds.Attention);
    }

    private RequestOptions Reason(string motivo) => Audit.Reason(Member, motivo);
}

internal static class Audit
{
    public static RequestOptions Reason(SocketGuildUser moderator, string reason) =>
        new() { AuditLogReason = Text.Truncate($"{moderator.Username}: {reason}", 500) };
}

public static class Hierarchy
{
    /// <summary>Un moderador solo actúa sobre quien está por debajo, y el bot no puede tocar a quien tiene encima.</summary>
    public static string? Reject(SocketGuildUser moderator, SocketGuildUser target)
    {
        if (target.Id == moderator.Id) return "No puedes hacértelo a ti mismo.";
        if (target.Id == target.Guild.CurrentUser.Id) return "A mí no, por favor.";
        if (target.Id == target.Guild.OwnerId) return "No se puede sancionar al dueño del servidor.";
        if (moderator.Id != moderator.Guild.OwnerId && target.Hierarchy >= moderator.Hierarchy) return "Ese miembro tiene un rol igual o superior al tuyo.";
        if (target.Hierarchy >= target.Guild.CurrentUser.Hierarchy) return "Ese miembro tiene un rol superior al mío.";
        return null;
    }
}
