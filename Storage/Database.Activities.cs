using Microsoft.Data.Sqlite;

namespace DiscordServerSetup.Storage;

public record Ticket(long Id, ulong GuildId, ulong UserId, string Type, ulong? ChannelId, bool IsOpen);

public record Giveaway(long Id, ulong GuildId, ulong ChannelId, ulong? MessageId, ulong HostId, string Prize, int Winners, long EndsAt, bool IsOpen);

public sealed partial class Database
{
    // ---- Tickets ----

    /// <summary>Abre un ticket. Null si el usuario ya tiene uno: el índice único lo garantiza aunque pulse dos veces.</summary>
    public long? OpenTicket(ulong guildId, ulong userId, string type)
    {
        try
        {
            return Scalar<long>("""
                INSERT INTO tickets (guild_id, user_id, type, opened_at) VALUES ($g, $u, $t, $now) RETURNING id
                """, ("g", guildId), ("u", userId), ("t", type), ("now", Now));
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
        {
            return null;
        }
    }

    public void SetTicketChannel(long id, ulong channelId) =>
        Execute("UPDATE tickets SET channel_id = $c WHERE id = $id", ("c", channelId), ("id", id));

    /// <summary>Cierra el ticket. False si ya estaba cerrado.</summary>
    public bool CloseTicket(long id) =>
        Execute("UPDATE tickets SET is_open = 0 WHERE id = $id AND is_open = 1", ("id", id)) == 1;

    /// <summary>Tickets que se quedaron sin canal porque el bot se apagó mientras los abría.</summary>
    public int CloseUnfinishedTickets() => Execute("UPDATE tickets SET is_open = 0 WHERE is_open = 1 AND channel_id IS NULL");

    public void ReopenTicket(long id) => Execute("UPDATE tickets SET is_open = 1 WHERE id = $id", ("id", id));

    public Ticket? GetTicketByChannel(ulong channelId) =>
        Query(TicketColumns + "WHERE channel_id = $c", MapTicket, ("c", channelId)).FirstOrDefault();

    public Ticket? GetOpenTicket(ulong guildId, ulong userId) =>
        Query(TicketColumns + "WHERE guild_id = $g AND user_id = $u AND is_open = 1", MapTicket,
            ("g", guildId), ("u", userId)).FirstOrDefault();

    private const string TicketColumns = "SELECT id, guild_id, user_id, type, channel_id, is_open FROM tickets ";

    private static Ticket MapTicket(SqliteDataReader r) =>
        new(r.GetInt64(0), Id(r, 1), Id(r, 2), r.GetString(3), r.IsDBNull(4) ? null : Id(r, 4), r.GetInt64(5) == 1);

    // ---- Salas de voz temporales ----

    public void AddTempVoice(ulong channelId, ulong guildId, ulong ownerId) =>
        Execute("INSERT OR REPLACE INTO temp_voice VALUES ($c, $g, $o)", ("c", channelId), ("g", guildId), ("o", ownerId));

    public ulong? GetTempVoiceOwner(ulong channelId)
    {
        var owner = Scalar<long>("SELECT owner_id FROM temp_voice WHERE channel_id = $c", ("c", channelId));
        return owner == 0 ? null : (ulong)owner;
    }

    public void SetTempVoiceOwner(ulong channelId, ulong ownerId) =>
        Execute("UPDATE temp_voice SET owner_id = $o WHERE channel_id = $c", ("o", ownerId), ("c", channelId));

    public bool RemoveTempVoice(ulong channelId) =>
        Execute("DELETE FROM temp_voice WHERE channel_id = $c", ("c", channelId)) == 1;

    public List<ulong> GetTempVoices(ulong guildId) =>
        Query("SELECT channel_id FROM temp_voice WHERE guild_id = $g", r => Id(r, 0), ("g", guildId));

    // ---- Sorteos ----

    public long AddGiveaway(ulong guildId, ulong channelId, ulong hostId, string prize, int winners, long endsAt) =>
        Scalar<long>("""
            INSERT INTO giveaways (guild_id, channel_id, host_id, prize, winners, ends_at)
            VALUES ($g, $c, $h, $p, $w, $e) RETURNING id
            """, ("g", guildId), ("c", channelId), ("h", hostId), ("p", prize), ("w", (long)winners), ("e", endsAt));

    public void SetGiveawayMessage(long id, ulong messageId) =>
        Execute("UPDATE giveaways SET message_id = $m WHERE id = $id", ("m", messageId), ("id", id));

    public void DeleteGiveaway(long id) => Execute("DELETE FROM giveaways WHERE id = $id", ("id", id));

    public Giveaway? GetGiveaway(ulong guildId, long id) =>
        Query(GiveawayColumns + "WHERE guild_id = $g AND id = $id", MapGiveaway, ("g", guildId), ("id", id)).FirstOrDefault();

    public List<Giveaway> GetDueGiveaways() =>
        Query(GiveawayColumns + "WHERE is_open = 1 AND ends_at <= $now", MapGiveaway, ("now", Now));

    /// <summary>Cierra el sorteo una única vez, aunque coincidan el temporizador y /sorteo terminar.</summary>
    public bool CloseGiveaway(long id) =>
        Execute("UPDATE giveaways SET is_open = 0 WHERE id = $id AND is_open = 1", ("id", id)) == 1;

    /// <summary>Apunta o desapunta al usuario. Null si el sorteo ya terminó.</summary>
    public (bool Joined, int Entries)? ToggleEntry(ulong guildId, long id, ulong userId) =>
        Transaction<(bool, int)?>((c, t) =>
        {
            var open = ReadScalar<long>(c, t,
                "SELECT COUNT(*) FROM giveaways WHERE guild_id = $g AND id = $id AND is_open = 1 AND ends_at > $now",
                ("g", guildId), ("id", id), ("now", Now));
            if (open == 0) return null;
            var left = Run(c, t, "DELETE FROM giveaway_entries WHERE giveaway_id = $id AND user_id = $u",
                ("id", id), ("u", userId)) == 1;
            if (!left)
                Run(c, t, "INSERT INTO giveaway_entries VALUES ($id, $u)", ("id", id), ("u", userId));
            return (!left, ReadScalar<int>(c, t, "SELECT COUNT(*) FROM giveaway_entries WHERE giveaway_id = $id", ("id", id)));
        });

    public List<ulong> GetEntries(long id) =>
        Query("SELECT user_id FROM giveaway_entries WHERE giveaway_id = $id", r => Id(r, 0), ("id", id));

    private const string GiveawayColumns =
        "SELECT id, guild_id, channel_id, message_id, host_id, prize, winners, ends_at, is_open FROM giveaways ";

    private static Giveaway MapGiveaway(SqliteDataReader r) =>
        new(r.GetInt64(0), Id(r, 1), Id(r, 2), r.IsDBNull(3) ? null : Id(r, 3), Id(r, 4), r.GetString(5),
            r.GetInt32(6), r.GetInt64(7), r.GetInt64(8) == 1);
}
