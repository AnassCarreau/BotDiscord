using Discord;

namespace DiscordServerSetup.Models;

public class RolesData
{
    public List<RoleConfig> Roles { get; set; } = new();
}

public class RoleConfig
{
    public string Name { get; set; } = "";
    public string? Color { get; set; }
    public bool Hoist { get; set; }
    public bool Mentionable { get; set; }
    public int Position { get; set; }
    public string? Category { get; set; }
    public string? Description { get; set; }
    public List<string>? Permissions { get; set; }

    public Color GetDiscordColor()
    {
        if (string.IsNullOrEmpty(Color)) return Discord.Color.Default;

        try
        {
            var hex = Color.TrimStart('#');
            if (hex.Length == 6)
            {
                var r = Convert.ToInt32(hex.Substring(0, 2), 16);
                var g = Convert.ToInt32(hex.Substring(2, 2), 16);
                var b = Convert.ToInt32(hex.Substring(4, 2), 16);
                return new Color(r, g, b);
            }
        }
        catch { }

        return Discord.Color.Default;
    }

    public GuildPermissions GetGuildPermissions()
    {
        if (Permissions == null || !Permissions.Any())
            return GuildPermissions.None;

        var perms = GuildPermissions.None;

        foreach (var p in Permissions)
        {
            perms = p.ToLower() switch
            {
                "administrator" => perms.Modify(administrator: true),
                "manageguild" => perms.Modify(manageGuild: true),
                "managechannels" => perms.Modify(manageChannels: true),
                "manageroles" => perms.Modify(manageRoles: true),
                "managemessages" => perms.Modify(manageMessages: true),
                "kickmembers" => perms.Modify(kickMembers: true),
                "banmembers" => perms.Modify(banMembers: true),
                "mentioneveryone" => perms.Modify(mentionEveryone: true),
                "mutemembers" => perms.Modify(muteMembers: true),
                "deafenmembers" => perms.Modify(deafenMembers: true),
                "movemembers" => perms.Modify(moveMembers: true),
                "managenicknames" => perms.Modify(manageNicknames: true),
                "viewauditlog" => perms.Modify(viewAuditLog: true),
                "sendmessages" => perms.Modify(sendMessages: true),
                "embedlinks" => perms.Modify(embedLinks: true),
                "attachfiles" => perms.Modify(attachFiles: true),
                "addreactions" => perms.Modify(addReactions: true),
                "useexternalemojis" => perms.Modify(useExternalEmojis: true),
                "useexternalstickers" => perms.Modify(useExternalStickers: true),
                "connect" => perms.Modify(connect: true),
                "speak" => perms.Modify(speak: true),
                "stream" => perms.Modify(stream: true),
                "usevad" => perms.Modify(useVoiceActivation: true),
                "priorityspeaker" => perms.Modify(prioritySpeaker: true),
                "createinstantinvite" => perms.Modify(createInstantInvite: true),
                "managethreads" => perms.Modify(manageThreads: true),
                "moderatemembers" => perms.Modify(moderateMembers: true),
                "manageevents" => perms.Modify(manageEvents: true),
                "createevents" => perms.Modify(createEvents: true),
                "viewguildinsights" => perms.Modify(viewGuildInsights: true),
                "managewebhooks" => perms.Modify(manageWebhooks: true),
                "createpublicthreads" => perms.Modify(createPublicThreads: true),
                "createprivatethreads" => perms.Modify(createPrivateThreads: true),
                "sendmessagesinthreads" => perms.Modify(sendMessagesInThreads: true),
                "usesoundboard" => perms.Modify(useSoundboard: true),
                "useexternalsounds" => perms.Modify(useExternalSounds: true),
                "sendvoicemessages" => perms.Modify(sendVoiceMessages: true),
                "sendpolls" => perms.Modify(sendPolls: true),
                "readmessagehistory" => perms.Modify(readMessageHistory: true),
                "useexternalapps" => perms.Modify(useExternalApps: true),
                _ => perms
            };
        }

        return perms;
    }
}