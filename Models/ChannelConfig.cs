namespace DiscordServerSetup.Models;

public class ChannelsData
{
    public List<CategoryConfig> Categories { get; set; } = new();
}

public class CategoryConfig
{
    public string Name { get; set; } = "";
    public int Position { get; set; }
    public List<ChannelConfig> Channels { get; set; } = new();
    public List<PermissionOverwriteConfig> Permissions { get; set; } = new();
}

public class ChannelConfig
{
    public string Name { get; set; } = "";

    /// <summary>text, announcement, voice, stage o forum.</summary>
    public string Type { get; set; } = "text";

    public string? Topic { get; set; }
    public int? Slowmode { get; set; }
    public bool? Nsfw { get; set; }
    public int? UserLimit { get; set; }
    public int? Bitrate { get; set; }
    public int? VideoQualityMode { get; set; }
    public int Position { get; set; }
    public bool? RequireTag { get; set; }

    /// <summary>List o Grid (solo foros).</summary>
    public string? DefaultLayout { get; set; }

    public List<ForumTagConfig> ForumTags { get; set; } = new();
    public List<PermissionOverwriteConfig> Permissions { get; set; } = new();

    public ChannelKind Kind => Type.ToLowerInvariant() switch
    {
        "text" => ChannelKind.Text,
        "announcement" or "news" => ChannelKind.Announcement,
        "voice" => ChannelKind.Voice,
        "stage" => ChannelKind.Stage,
        "forum" => ChannelKind.Forum,
        _ => ChannelKind.Unknown
    };

    /// <summary>Discord solo permite estos tipos en servidores con Comunidad activada.</summary>
    public bool NeedsCommunity => Kind is ChannelKind.Announcement or ChannelKind.Stage or ChannelKind.Forum;
}

public enum ChannelKind { Unknown, Text, Announcement, Voice, Stage, Forum }

public class ForumTagConfig
{
    public string Name { get; set; } = "";
    public string? Emoji { get; set; }
    public bool ModOnly { get; set; }
}

public class PermissionOverwriteConfig
{
    /// <summary>"everyone" o el nombre exacto de un rol de la plantilla.</summary>
    public string Target { get; set; } = "";

    public List<string>? Allow { get; set; }
    public List<string>? Deny { get; set; }

    public bool IsEveryone => Target.TrimStart('@').Equals("everyone", StringComparison.OrdinalIgnoreCase);
}
