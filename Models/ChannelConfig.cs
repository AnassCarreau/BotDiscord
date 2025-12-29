namespace DiscordServerSetup.Models;

public class ChannelsData
{
    public List<CategoryConfig> Categories { get; set; } = new();
}

public class CategoryConfig
{
    public string Name { get; set; } = "";
    public int Position { get; set; }
    public List<ChannelConfig>? Channels { get; set; }
    public List<PermissionOverwriteConfig>? Permissions { get; set; }
}

public class ChannelConfig
{
    public string Name { get; set; } = "";
    public string Type { get; set; } = "text";
    public string? Topic { get; set; }
    public int? Slowmode { get; set; }
    public bool? Nsfw { get; set; }
    public int? UserLimit { get; set; }
    public int? Bitrate { get; set; }
    public int? VideoQualityMode { get; set; }
    public int Position { get; set; }
    public bool? RequireTag { get; set; }
    public string? DefaultLayout { get; set; }
    public List<ForumTagConfig>? ForumTags { get; set; }
    public List<PermissionOverwriteConfig>? Permissions { get; set; }
}

public class ForumTagConfig
{
    public string Name { get; set; } = "";
    public string? Emoji { get; set; }
    public bool ModOnly { get; set; }
}

public class PermissionOverwriteConfig
{
    public string Target { get; set; } = "";
    public string TargetType { get; set; } = "role";
    public List<string>? Allow { get; set; }
    public List<string>? Deny { get; set; }
}