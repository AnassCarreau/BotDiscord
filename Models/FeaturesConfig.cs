namespace DiscordServerSetup.Models;

/// <summary>Módulos integrados. Un módulo a null queda desactivado en esa plantilla.</summary>
public class FeaturesConfig
{
    public WelcomeConfig? Welcome { get; set; }
    public PanelConfig? Rules { get; set; }
    public VerificationConfig? Verification { get; set; }
    public SelfRolesConfig? SelfRoles { get; set; }
    public LevelsConfig? Levels { get; set; }
    public EconomyConfig? Economy { get; set; }
    public TicketsConfig? Tickets { get; set; }
    public TempVoiceConfig? TempVoice { get; set; }
    public ConfessionsConfig? Confessions { get; set; }
    public GiveawaysConfig? Giveaways { get; set; }
    public BirthdaysConfig? Birthdays { get; set; }
    public SuggestionsConfig? Suggestions { get; set; }
    public LogsConfig? Logs { get; set; }
    public ModerationConfig? Moderation { get; set; }
    public AutoModConfig? AutoMod { get; set; }
    public AntiRaidConfig? AntiRaid { get; set; }
    public MemberCounterConfig? MemberCounter { get; set; }
    public FreeGamesConfig? FreeGames { get; set; }
    public PrayerTimesConfig? PrayerTimes { get; set; }
    public DailyVerseConfig? DailyVerse { get; set; }
}

public class PanelConfig
{
    public string Channel { get; set; } = "";
    public string Title { get; set; } = "";
    public string Message { get; set; } = "";
}

/// <summary>Admite {usuario}, {nombre}, {servidor} y {miembros}.</summary>
public class WelcomeConfig : PanelConfig
{
    public string? Goodbye { get; set; }

    /// <summary>Rol que se da al entrar. Úsalo solo si la plantilla no tiene verificación.</summary>
    public string? AutoRole { get; set; }
}

public class VerificationConfig : PanelConfig
{
    public string Role { get; set; } = "";
    public string Button { get; set; } = "Verificarme";
    public int MinAccountAgeDays { get; set; }
    public bool Captcha { get; set; } = true;
}

public class SelfRolesConfig : PanelConfig
{
    public List<SelfRoleGroup> Groups { get; set; } = new();
}

public class SelfRoleGroup
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";

    /// <summary>Cuántos roles del grupo se pueden tener a la vez. 0 = todos.</summary>
    public int Max { get; set; }

    public List<string> Roles { get; set; } = new();
}

public class LevelsConfig
{
    /// <summary>Canal de anuncios de subida de nivel. Null = en el mismo canal.</summary>
    public string? AnnounceChannel { get; set; }
    public int XpMin { get; set; } = 15;
    public int XpMax { get; set; } = 25;
    public int CooldownSeconds { get; set; } = 60;
    public int VoiceXpPerMinute { get; set; } = 5;

    /// <summary>true = se acumulan los roles de nivel; false = solo el más alto.</summary>
    public bool StackRoles { get; set; }
    public List<LevelReward> Rewards { get; set; } = new();
}

public class LevelReward
{
    public int Level { get; set; }
    public string Role { get; set; } = "";
}

public class EconomyConfig
{
    public string Currency { get; set; } = "monedas";
    public string Symbol { get; set; } = "🪙";
    public int DailyAmount { get; set; } = 250;
    public int WorkMin { get; set; } = 50;
    public int WorkMax { get; set; } = 200;
    public int WorkCooldownMinutes { get; set; } = 60;
    public int CrimeMin { get; set; } = 150;
    public int CrimeMax { get; set; } = 600;
    public int CrimeSuccessPercent { get; set; } = 45;
    public int CrimeCooldownMinutes { get; set; } = 120;
    public int MaxBet { get; set; } = 10_000;
    public List<string> WorkPhrases { get; set; } = new();
    public List<ShopItem> Shop { get; set; } = new();
}

public class ShopItem
{
    public string Role { get; set; } = "";
    public long Price { get; set; }
    public string? Description { get; set; }

    /// <summary>Comprar un rol quita los demás del mismo grupo (por ejemplo, colores).</summary>
    public string? Group { get; set; }
}

public class TicketsConfig : PanelConfig
{
    /// <summary>Categoría donde se abren los tickets.</summary>
    public string Category { get; set; } = "";
    public List<string> StaffRoles { get; set; } = new();
    public List<TicketType> Types { get; set; } = new();
}

public class TicketType
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public string? Emoji { get; set; }
}

public class TempVoiceConfig
{
    public string HubChannel { get; set; } = "";
    public string NameFormat { get; set; } = "🔊 Sala de {nombre}";
}

public class ConfessionsConfig : PanelConfig
{
    public int CooldownSeconds { get; set; } = 120;
}

public class GiveawaysConfig
{
    public string Channel { get; set; } = "";
    public string? PingRole { get; set; }
}

public class BirthdaysConfig
{
    public string Channel { get; set; } = "";
    public string? Role { get; set; }
    public string Message { get; set; } = "🎂 ¡Hoy es el cumpleaños de {usuario}! 🎉";
}

public class SuggestionsConfig
{
    public string ForumChannel { get; set; } = "";
}

public class LogsConfig
{
    public string Channel { get; set; } = "";
}

public class ModerationConfig
{
    public List<WarnAction> WarnActions { get; set; } = new();
}

public class WarnAction
{
    public int Count { get; set; }

    /// <summary>timeout, kick o ban.</summary>
    public string Action { get; set; } = "timeout";
    public int Minutes { get; set; } = 60;
}

public class AutoModConfig
{
    public bool BlockInvites { get; set; } = true;
    public bool BlockSpam { get; set; } = true;
    public bool BlockSlurs { get; set; } = true;
    public bool BlockSexualContent { get; set; } = true;
    public int MentionLimit { get; set; } = 6;
    public List<string> BlockedWords { get; set; } = new();
    public List<string> ExemptRoles { get; set; } = new();
}

public class AntiRaidConfig
{
    public int Joins { get; set; } = 10;
    public int Seconds { get; set; } = 10;
    public int PauseInvitesMinutes { get; set; } = 60;
}

public class MemberCounterConfig
{
    public string Channel { get; set; } = "";
    public string Format { get; set; } = "👥 Miembros: {miembros}";
}

public class FreeGamesConfig
{
    public string Channel { get; set; } = "";
    public string? PingRole { get; set; }
}

public class PrayerTimesConfig
{
    public string Channel { get; set; } = "";

    /// <summary>Método de cálculo de api.aladhan.com. Null = el que la API elige según el país.</summary>
    public int? Method { get; set; }
    public List<PrayerCity> Cities { get; set; } = new();
}

public class PrayerCity
{
    public string City { get; set; } = "";
    public string Country { get; set; } = "";

    /// <summary>Avisa también en el momento de cada rezo (no solo en la tabla diaria).</summary>
    public bool Notify { get; set; }
}

public class DailyVerseConfig
{
    public string Channel { get; set; } = "";
    public int Hour { get; set; } = 9;
    public string Edition { get; set; } = "es.cortes";
}
