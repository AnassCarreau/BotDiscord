using Discord;
using DiscordServerSetup.Models;

namespace DiscordServerSetup.Core;

public static class Embeds
{
    public static readonly Color Good = new(0x57F287);
    public static readonly Color Bad = new(0xED4245);
    public static readonly Color Neutral = new(0x5865F2);
    public static readonly Color Attention = new(0xFEE75C);

    public static Color ColorOf(ServerTemplate? template) =>
        Text.TryParseColor(template?.Color, out var color) ? color : Neutral;

    public static Embed Panel(ServerTemplate template, PanelConfig panel) =>
        new EmbedBuilder().WithTitle(panel.Title).WithDescription(panel.Message).WithColor(ColorOf(template)).Build();

    public static Embed Simple(string text, Color? color = null) =>
        new EmbedBuilder().WithDescription(Text.Truncate(text, 4000)).WithColor(color ?? Neutral).Build();
}
