namespace DiscordServerSetup.Storage;

public enum GuildState { None, Building, Ready }

public sealed partial class Database
{
    // ---- Servidores montados ----

    public (string Template, GuildState State)? GetGuild(ulong guildId) =>
        Query("SELECT template, state FROM guilds WHERE guild_id = $g",
                r => ((string Template, GuildState State)?)(r.GetString(0), Enum.Parse<GuildState>(r.GetString(1))),
                ("g", guildId))
            .FirstOrDefault();

    public void SetGuild(ulong guildId, string template, GuildState state) =>
        Execute("""
            INSERT INTO guilds VALUES ($g, $t, $s, $now)
            ON CONFLICT (guild_id) DO UPDATE SET template = $t, state = $s, updated_at = $now
            """, ("g", guildId), ("t", template), ("s", state.ToString()), ("now", Now));

    /// <summary>Olvida la estructura del servidor (no los niveles ni la economía) para poder montarlo de nuevo.</summary>
    public void ForgetGuild(ulong guildId) => Transaction((c, t) =>
        Run(c, t, "DELETE FROM guilds WHERE guild_id = $g", ("g", guildId)) +
        Run(c, t, "DELETE FROM resources WHERE guild_id = $g", ("g", guildId)));

    // ---- Recursos creados: rol, canal, categoría, panel... ----

    public ulong? GetResource(ulong guildId, string kind, string key)
    {
        var id = Scalar<long>("SELECT discord_id FROM resources WHERE guild_id = $g AND kind = $k AND key = $n",
            ("g", guildId), ("k", kind), ("n", key));
        return id == 0 ? null : (ulong)id;
    }

    public string? GetResourceExtra(ulong guildId, string kind, string key) =>
        Scalar<string>("SELECT extra FROM resources WHERE guild_id = $g AND kind = $k AND key = $n",
            ("g", guildId), ("k", kind), ("n", key));

    public void SetResource(ulong guildId, string kind, string key, ulong discordId, string? extra = null) =>
        Execute("""
            INSERT INTO resources VALUES ($g, $k, $n, $id, $x)
            ON CONFLICT (guild_id, kind, key) DO UPDATE SET discord_id = $id, extra = $x
            """, ("g", guildId), ("k", kind), ("n", key), ("id", discordId), ("x", extra));

    public void RemoveResource(ulong guildId, string kind, string key) =>
        Execute("DELETE FROM resources WHERE guild_id = $g AND kind = $k AND key = $n", ("g", guildId), ("k", kind), ("n", key));

    // ---- Publicaciones ya hechas (juegos gratis, rezos, cumpleaños...) ----

    /// <summary>Reserva una publicación. Devuelve false si ya se hizo.</summary>
    public bool TryPublish(ulong guildId, string feed, string key) =>
        Execute("INSERT OR IGNORE INTO published VALUES ($g, $f, $k, $now)",
            ("g", guildId), ("f", feed), ("k", key), ("now", Now)) == 1;

    /// <summary>Deshace la reserva cuando el envío falla, para reintentarlo más tarde.</summary>
    public void Unpublish(ulong guildId, string feed, string key) =>
        Execute("DELETE FROM published WHERE guild_id = $g AND feed = $f AND key = $k",
            ("g", guildId), ("f", feed), ("k", key));

    public void PrunePublished(TimeSpan olderThan) =>
        Execute("DELETE FROM published WHERE created_at < $t", ("t", Now - (long)olderThan.TotalSeconds));

    public long NextCounter(ulong guildId, string name) =>
        Scalar<long>("""
            INSERT INTO counters VALUES ($g, $n, 1)
            ON CONFLICT (guild_id, name) DO UPDATE SET value = value + 1 RETURNING value
            """, ("g", guildId), ("n", name));
}
