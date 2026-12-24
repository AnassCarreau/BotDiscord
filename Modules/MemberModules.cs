using System.Collections.Concurrent;
using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using DiscordServerSetup.Core;
using DiscordServerSetup.Features;
using DiscordServerSetup.Models;
using DiscordServerSetup.Services;
using DiscordServerSetup.Storage;

namespace DiscordServerSetup.Modules;

public class CaptchaModal : IModal
{
    public string Title => "Verificación";

    [ModalTextInput("answer")] public string Answer { get; set; } = "";
}

public class VerificationModule(GuildRegistry registry, VerificationFeature verification) : GuildModule
{
    private VerificationConfig? Config => registry.Feature(Context.Guild.Id, f => f.Verification);

    [ComponentInteraction("verify")]
    public async Task Verify()
    {
        if (Config is not { } config) return;
        if (verification.Reject(Member, config) is { } reason) await ReplyPrivateAsync(reason);
        else if (config.Captcha) await RespondWithModalAsync(verification.CreateChallenge(Member));
        else await CompleteAsync(config);
    }

    [ModalInteraction("verify:captcha")]
    public async Task Answer(CaptchaModal modal)
    {
        if (Config is not { } config) return;
        if (!verification.CheckChallenge(Member, modal.Answer)) await ReplyPrivateAsync("❌ No es correcto o ha caducado. Pulsa el botón para intentarlo otra vez.");
        else if (verification.Reject(Member, config) is { } reason) await ReplyPrivateAsync(reason);
        else await CompleteAsync(config);
    }

    private async Task CompleteAsync(VerificationConfig config)
    {
        await DeferAsync(ephemeral: true);
        await verification.VerifyAsync(Member, config);
        await ReplyPrivateAsync($"✅ ¡Verificado! Ya puedes entrar en **{Format.Sanitize(Context.Guild.Name)}**.");
    }
}

public class SelfRolesModule(SelfRolesFeature selfRoles) : GuildModule
{
    [ComponentInteraction("roles:*")]
    public async Task Select(string groupId, string[] selected)
    {
        await DeferAsync(ephemeral: true);
        if (await selfRoles.ApplyAsync(Member, groupId, selected) is not { } change)
        {
            await ReplyPrivateAsync("Este menú ya no está disponible.");
            return;
        }
        var lines = change.Added.Select(r => $"➕ {r.Mention}").Concat(change.Removed.Select(r => $"➖ {r.Mention}")).ToList();
        await FollowupAsync(lines.Count == 0 ? "No ha cambiado nada." : string.Join('\n', lines), ephemeral: true, allowedMentions: AllowedMentions.None);
    }
}

public class LevelsModule(GuildRegistry registry, Database db) : GuildModule
{
    [RequireLevels, SlashCommand("nivel", "Tu nivel y experiencia, o los de otro miembro")]
    public async Task Level([Summary("miembro")] SocketGuildUser? miembro = null)
    {
        var user = miembro ?? Member;
        var xp = db.GetXp(Context.Guild.Id, user.Id);
        var (level, current, needed) = LevelMath.Progress(xp);
        var filled = (int)(current * 12 / needed);
        var next = registry.Feature(Context.Guild.Id, f => f.Levels)!.Rewards.Where(r => r.Level > level).MinBy(r => r.Level);
        var embed = new EmbedBuilder()
            .WithAuthor(user.DisplayName, user.GetDisplayAvatarUrl())
            .WithDescription($"**Nivel {level}** · puesto n.º {db.GetXpRank(Context.Guild.Id, xp)}\n" +
                             $"`{new string('█', filled)}{new string('░', 12 - filled)}` {Text.Number(current)} / {Text.Number(needed)} XP" +
                             (next == null ? "" : $"\nPróxima recompensa: **{next.Role}** en el nivel {next.Level}"))
            .WithColor(Embeds.ColorOf(registry.Template(Context.Guild.Id)));
        await RespondAsync(embed: embed.Build());
    }

    [RequireLevels, SlashCommand("ranking", "Los diez miembros con más nivel")]
    public Task Ranking() => RespondAsync(embed: Leaderboard.Build("🏆 Ranking de niveles", db.TopXp(Context.Guild.Id, 10),
        xp => $"nivel {LevelMath.LevelFor(xp)} · {Text.Number(xp)} XP"));
}

internal static class Leaderboard
{
    public static Embed Build(string title, List<(ulong UserId, long Value)> rows, Func<long, string> format) =>
        new EmbedBuilder().WithTitle(title).WithColor(Embeds.Attention)
            .WithDescription(rows.Count == 0 ? "Todavía no hay nadie. ¡Sé el primero!" : string.Join('\n', rows.Select((r, i) =>
                $"{(i < 3 ? new[] { "🥇", "🥈", "🥉" }[i] : $"**{i + 1}.**")} {MentionUtils.MentionUser(r.UserId)} — {format(r.Value)}")))
            .Build();
}

public class EconomyModule(GuildRegistry registry, Database db) : GuildModule
{
    private static readonly ConcurrentDictionary<(ulong Guild, ulong User), bool> Buying = new();

    private EconomyConfig Config => registry.Feature(Context.Guild.Id, f => f.Economy)!;
    private string Money(long amount) => $"{Config.Symbol} **{Text.Number(amount)}** {Config.Currency}";

    [RequireEconomy, SlashCommand("saldo", "Tu dinero, o el de otro miembro")]
    public Task Balance([Summary("miembro")] SocketGuildUser? miembro = null) => RespondAsync(embed: Embeds.Simple(
        $"{(miembro ?? Member).Mention} tiene {Money(db.GetBalance(Context.Guild.Id, (miembro ?? Member).Id))}."));

    [RequireEconomy, SlashCommand("ricos", "Los diez miembros con más dinero")]
    public Task Richest() => RespondAsync(embed: Leaderboard.Build("💰 Los más ricos", db.TopBalance(Context.Guild.Id, 10), Money));

    [RequireEconomy, SlashCommand("diario", "Cobra tu recompensa diaria. La racha la aumenta")]
    public async Task Daily()
    {
        var zone = registry.Template(Context.Guild.Id)!.Zone;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).DateTime);
        if (db.ClaimDaily(Context.Guild.Id, Member.Id, today.DayNumber, Config.DailyAmount) is { } reward)
            await RespondAsync(embed: Embeds.Simple($"📅 Has cobrado {Money(reward.Amount)}. Racha: **{reward.Streak}** {(reward.Streak == 1 ? "día" : "días")}.", Embeds.Good));
        else
            await ReplyPrivateAsync("Ya has cobrado hoy. Vuelve mañana para mantener la racha.");
    }

    [RequireEconomy, SlashCommand("trabajar", "Gana dinero honradamente")]
    public async Task Work()
    {
        var c = Config;
        var (state, wait) = db.TryUse(Context.Guild.Id, Member.Id, "work", TimeSpan.FromMinutes(c.WorkCooldownMinutes));
        if (state == CooldownResult.Waiting) { await WaitAsync(wait); return; }
        var amount = Casino.Between(c.WorkMin, c.WorkMax);
        db.Deposit(Context.Guild.Id, Member.Id, amount);
        var phrase = c.WorkPhrases.Count > 0 ? c.WorkPhrases[Casino.Roll(c.WorkPhrases.Count)] : "Has hecho un buen trabajo.";
        await RespondAsync(embed: Embeds.Simple($"💼 {phrase} Ganas {Money(amount)}.", Embeds.Good));
    }

    [RequireEconomy, SlashCommand("crimen", "Arriésgate: más dinero o una multa")]
    public async Task Crime()
    {
        var c = Config;
        var (state, wait) = db.TryUse(Context.Guild.Id, Member.Id, "crime", TimeSpan.FromMinutes(c.CrimeCooldownMinutes));
        if (state == CooldownResult.Waiting) { await WaitAsync(wait); return; }
        var amount = Casino.Between(c.CrimeMin, c.CrimeMax);
        if (Casino.Roll(100) < c.CrimeSuccessPercent)
        {
            db.Deposit(Context.Guild.Id, Member.Id, amount);
            await RespondAsync(embed: Embeds.Simple($"🕶️ Golpe perfecto. Te llevas {Money(amount)}.", Embeds.Good));
        }
        else
        {
            var fine = db.WithdrawUpTo(Context.Guild.Id, Member.Id, amount / 2);
            await RespondAsync(embed: Embeds.Simple($"🚔 Te han pillado. Pagas una multa de {Money(fine)}.", Embeds.Bad));
        }
    }

    [RequireEconomy, SlashCommand("pagar", "Envía dinero a otro miembro")]
    public async Task Pay([Summary("miembro")] SocketGuildUser miembro, [Summary("cantidad"), MinValue(1), MaxValue(1_000_000_000)] int cantidad)
    {
        if (miembro.IsBot || miembro.Id == Member.Id) await ReplyPrivateAsync("Elige a otro miembro.");
        else if (!db.Transfer(Context.Guild.Id, Member.Id, miembro.Id, cantidad)) await ReplyPrivateAsync("No tienes tanto dinero.");
        else await RespondAsync($"{miembro.Mention}", embed: Embeds.Simple($"💸 {Member.Mention} te ha enviado {Money(cantidad)}.", Embeds.Good),
            allowedMentions: new AllowedMentions { UserIds = [miembro.Id] });
    }

    [RequireEconomy, SlashCommand("tragaperras", "Apuesta en la máquina")]
    public async Task Slots([Summary("apuesta"), MinValue(2)] int apuesta)
    {
        if (!await CheckBetAsync(apuesta)) return;
        var (a, b, c) = (Casino.Roll(Casino.Symbols.Length), Casino.Roll(Casino.Symbols.Length), Casino.Roll(Casino.Symbols.Length));
        await SettleAsync(apuesta, Casino.SlotsPayout(a, b, c, apuesta), $"🎰 {Casino.Symbols[a]} │ {Casino.Symbols[b]} │ {Casino.Symbols[c]}");
    }

    [RequireEconomy, SlashCommand("ruleta", "Rojo y negro pagan el doble; verde, treinta y seis veces")]
    public async Task Roulette([Summary("color")] Casino.Bet color, [Summary("apuesta"), MinValue(1)] int apuesta)
    {
        if (!await CheckBetAsync(apuesta)) return;
        var number = Casino.Roll(37);
        var icon = Casino.ColorOf(number) switch { Casino.Bet.Rojo => "🔴", Casino.Bet.Negro => "⚫", _ => "🟢" };
        await SettleAsync(apuesta, Casino.RoulettePayout(number, color, apuesta), $"🎡 Sale el **{number}** {icon}");
    }

    private async Task<bool> CheckBetAsync(int stake)
    {
        if (stake <= Config.MaxBet) return true;
        await ReplyPrivateAsync($"La apuesta máxima es de {Money(Config.MaxBet)}.");
        return false;
    }

    private async Task SettleAsync(long stake, long payout, string result)
    {
        if (db.Bet(Context.Guild.Id, Member.Id, stake, payout) is not { } balance)
        {
            await ReplyPrivateAsync("No tienes dinero suficiente para esa apuesta.");
            return;
        }
        await RespondAsync(embed: Embeds.Simple(
            $"{result}\n{(payout > stake ? $"¡Ganas {Money(payout - stake)}!" : payout == stake ? "Recuperas lo apostado." : $"Pierdes {Money(stake - payout)}.")}\nSaldo: {Money(balance)}",
            payout > stake ? Embeds.Good : Embeds.Bad));
    }

    private Task WaitAsync(TimeSpan wait) => ReplyPrivateAsync(
        $"⏳ Podrás hacerlo de nuevo {TimestampTag.FormatFromDateTimeOffset(DateTimeOffset.UtcNow + wait, TimestampTagStyles.Relative)}.");

    [RequireEconomy, SlashCommand("tienda", "Compra roles con tu dinero")]
    public async Task Shop()
    {
        var items = Config.Shop;
        if (items.Count == 0) { await ReplyPrivateAsync("La tienda está vacía."); return; }
        var menu = new SelectMenuBuilder().WithCustomId("shop:buy").WithPlaceholder("Elige qué comprar");
        foreach (var (item, i) in items.Select((x, i) => (x, i)))
            menu.AddOption(Text.Truncate(item.Role, 100), i.ToString(), Text.Truncate($"{Text.Number(item.Price)} {Config.Currency}. {item.Description}", 100));
        await RespondAsync(ephemeral: true, components: new ComponentBuilder().WithSelectMenu(menu).Build(), embed: new EmbedBuilder()
            .WithTitle("🛒 Tienda").WithColor(Embeds.Attention)
            .WithDescription($"Tienes {Money(db.GetBalance(Context.Guild.Id, Member.Id))}.\n\n" +
                             string.Join('\n', items.Select(i => $"• **{i.Role}** — {Config.Symbol} {Text.Number(i.Price)}")))
            .Build());
    }

    [RequireEconomy, ComponentInteraction("shop:buy")]
    public async Task Buy(string[] selected)
    {
        await DeferAsync(ephemeral: true);
        if (!int.TryParse(selected.FirstOrDefault(), out var index) || Config.Shop.ElementAtOrDefault(index) is not { } item ||
            registry.Role(Context.Guild, item.Role) is not { } role)
        {
            await ReplyPrivateAsync("Ese artículo ya no está a la venta.");
            return;
        }
        var buyer = (Context.Guild.Id, Member.Id);
        if (!Buying.TryAdd(buyer, true)) { await ReplyPrivateAsync("Todavía estoy tramitando tu compra anterior."); return; }
        try { await PurchaseAsync(item, role); }
        finally { Buying.TryRemove(buyer, out _); }
    }

    private async Task PurchaseAsync(ShopItem item, SocketRole role)
    {
        // Se pregunta a Discord: la copia local tarda en enterarse de una compra recién hecha.
        var owned = (await Context.Client.Rest.GetGuildUserAsync(Context.Guild.Id, Member.Id)).RoleIds;
        if (owned.Contains(role.Id)) { await ReplyPrivateAsync($"Ya tienes {role.Mention}."); return; }
        if (!db.TryWithdraw(Context.Guild.Id, Member.Id, item.Price)) { await ReplyPrivateAsync("No tienes dinero suficiente."); return; }

        try { await Member.AddRoleAsync(role); }
        catch
        {
            db.Deposit(Context.Guild.Id, Member.Id, item.Price);   // no se cobra lo que no se entrega
            throw;
        }
        if (item.Group != null)
        {
            var others = registry.Roles(Context.Guild, Config.Shop.Where(i => i.Group == item.Group && i.Role != item.Role).Select(i => i.Role))
                .Where(r => owned.Contains(r.Id)).ToList();
            if (others.Count > 0) await Member.RemoveRolesAsync(others);
        }
        await ReplyPrivateAsync($"🛍️ Has comprado {role.Mention} por {Money(item.Price)}.");
    }
}
