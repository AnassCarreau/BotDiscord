using Discord;
using Discord.WebSocket;
using DiscordServerSetup.Core;
using DiscordServerSetup.Models;
using DiscordServerSetup.Services;
using DiscordServerSetup.Storage;

namespace DiscordServerSetup.Features;

/// <summary>Experiencia por mensajes y por voz, con roles de recompensa.</summary>
public class LevelsFeature(GuildRegistry registry, Database db, DiscordSocketClient client) : IEventFeature, IScheduledFeature
{
    public TimeSpan Interval => TimeSpan.FromMinutes(1);

    public void Attach(DiscordSocketClient c) =>
        c.MessageReceived += message => Log.Background("niveles", () => MessageAsync(message));

    private async Task MessageAsync(SocketMessage message)
    {
        if (message is not SocketUserMessage { Author: SocketGuildUser { IsBot: false } user }) return;
        if (registry.Feature(user.Guild.Id, f => f.Levels) is not { } config) return;

        var (before, after) = db.AddXp(user.Guild.Id, user.Id, Casino.Between(config.XpMin, config.XpMax), config.CooldownSeconds);
        await HandleGainAsync(user, config, before, after, message.Channel);
    }

    /// <summary>Experiencia de voz: hace falta compañía y no estar ensordecido ni en el canal de ausentes.</summary>
    public Task TickAsync(CancellationToken ct) => client.ForEachGuildAsync(guild => TickAsync(guild, ct), ct);

    private async Task TickAsync(SocketGuild guild, CancellationToken ct)
    {
        if (registry.Feature(guild.Id, f => f.Levels) is not { VoiceXpPerMinute: > 0 } config) return;
        foreach (var channel in guild.VoiceChannels.Where(v => v.Id != guild.AFKChannel?.Id))
        {
            var active = channel.ConnectedUsers.Where(u => u is { IsBot: false, IsSelfDeafened: false, IsDeafened: false }).ToList();
            if (active.Count < 2) continue;
            foreach (var user in active)
            {
                var (before, after) = db.AddXp(guild.Id, user.Id, config.VoiceXpPerMinute);
                await HandleGainAsync(user, config, before, after, null);
            }
        }
    }

    private async Task HandleGainAsync(SocketGuildUser user, LevelsConfig config, long before, long after, IMessageChannel? origin)
    {
        var level = LevelMath.LevelFor(after);
        if (level <= LevelMath.LevelFor(before)) return;

        await SyncRolesAsync(user);
        var channel = registry.TextChannel(user.Guild, config.AnnounceChannel) ?? origin;
        if (channel == null) return;
        var reward = config.Rewards.FirstOrDefault(r => r.Level == level);
        var text = $"🎉 {user.Mention} ha subido al **nivel {level}**" + (reward == null ? "." : $" y gana el rol **{reward.Role}**.");
        await channel.SendMessageAsync(text, allowedMentions: new AllowedMentions { UserIds = [user.Id] });
    }

    /// <summary>Ajusta los roles de nivel del miembro a su experiencia actual.</summary>
    public async Task SyncRolesAsync(SocketGuildUser user)
    {
        if (registry.Feature(user.Guild.Id, f => f.Levels) is not { Rewards.Count: > 0 } config) return;
        var level = LevelMath.LevelFor(db.GetXp(user.Guild.Id, user.Id));
        var deserved = RewardsFor(config, level).Select(r => registry.Role(user.Guild, r.Role)).OfType<IRole>().ToList();
        var others = config.Rewards.Select(r => registry.Role(user.Guild, r.Role)).OfType<IRole>().Except(deserved);

        var add = deserved.Where(r => !user.Roles.Contains(r)).ToList();
        var remove = others.Where(r => user.Roles.Contains(r)).ToList();
        if (add.Count > 0) await user.AddRolesAsync(add);
        if (remove.Count > 0) await user.RemoveRolesAsync(remove);
    }

    public static IEnumerable<LevelReward> RewardsFor(LevelsConfig config, int level)
    {
        var reached = config.Rewards.Where(r => r.Level <= level).OrderByDescending(r => r.Level);
        return config.StackRoles ? reached : reached.Take(1);
    }
}
