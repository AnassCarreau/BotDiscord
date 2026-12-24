namespace DiscordServerSetup.Storage;

public enum CooldownResult { Ready, Waiting }

public sealed partial class Database
{
    private const string EnsureMember = "INSERT OR IGNORE INTO members (guild_id, user_id) VALUES ($g, $u)";

    // ---- Niveles ----

    /// <summary>Suma experiencia. Con <paramref name="cooldown"/>, ignora los mensajes demasiado seguidos.</summary>
    /// <returns>Experiencia antes y después; iguales si no se sumó nada.</returns>
    public (long Before, long After) AddXp(ulong guildId, ulong userId, long amount, int cooldown = 0) =>
        Transaction((c, t) =>
        {
            Run(c, t, EnsureMember, ("g", guildId), ("u", userId));
            var before = ReadScalar<long>(c, t, "SELECT xp FROM members WHERE guild_id = $g AND user_id = $u",
                ("g", guildId), ("u", userId));
            var changed = Run(c, t, """
                UPDATE members SET xp = xp + $a, last_xp = CASE WHEN $cd > 0 THEN $now ELSE last_xp END
                WHERE guild_id = $g AND user_id = $u AND ($cd = 0 OR last_xp <= $now - $cd)
                """, ("g", guildId), ("u", userId), ("a", amount), ("cd", (long)cooldown), ("now", Now));
            return (before, changed == 1 ? before + amount : before);
        });

    public long GetXp(ulong guildId, ulong userId) =>
        Scalar<long>("SELECT xp FROM members WHERE guild_id = $g AND user_id = $u", ("g", guildId), ("u", userId));

    public long GetXpRank(ulong guildId, long xp) =>
        1 + Scalar<long>("SELECT COUNT(*) FROM members WHERE guild_id = $g AND xp > $x", ("g", guildId), ("x", xp));

    public List<(ulong UserId, long Value)> TopXp(ulong guildId, int limit) =>
        Query("SELECT user_id, xp FROM members WHERE guild_id = $g AND xp > 0 ORDER BY xp DESC, user_id LIMIT $l",
            r => (Id(r, 0), r.GetInt64(1)), ("g", guildId), ("l", limit));

    // ---- Economía ----

    public long GetBalance(ulong guildId, ulong userId) =>
        Scalar<long>("SELECT balance FROM members WHERE guild_id = $g AND user_id = $u", ("g", guildId), ("u", userId));

    public List<(ulong UserId, long Value)> TopBalance(ulong guildId, int limit) =>
        Query("SELECT user_id, balance FROM members WHERE guild_id = $g AND balance > 0 ORDER BY balance DESC, user_id LIMIT $l",
            r => (Id(r, 0), r.GetInt64(1)), ("g", guildId), ("l", limit));

    public void Deposit(ulong guildId, ulong userId, long amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        Transaction((c, t) => AddBalance(c, t, guildId, userId, amount));
    }

    /// <summary>Cobra solo si hay saldo suficiente.</summary>
    public bool TryWithdraw(ulong guildId, ulong userId, long amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        return Execute("UPDATE members SET balance = balance - $a WHERE guild_id = $g AND user_id = $u AND balance >= $a",
            ("a", amount), ("g", guildId), ("u", userId)) == 1;
    }

    /// <summary>Quita hasta <paramref name="amount"/> sin dejar el saldo en negativo y devuelve lo cobrado.</summary>
    public long WithdrawUpTo(ulong guildId, ulong userId, long amount) => Transaction((c, t) =>
    {
        var balance = ReadScalar<long>(c, t, "SELECT balance FROM members WHERE guild_id = $g AND user_id = $u",
            ("g", guildId), ("u", userId));
        var taken = Math.Clamp(amount, 0, balance);
        AddBalance(c, t, guildId, userId, -taken);
        return taken;
    });

    public bool Transfer(ulong guildId, ulong from, ulong to, long amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);
        return Transaction((c, t) =>
        {
            var paid = Run(c, t,
                "UPDATE members SET balance = balance - $a WHERE guild_id = $g AND user_id = $u AND balance >= $a",
                ("a", amount), ("g", guildId), ("u", from)) == 1;
            if (paid) AddBalance(c, t, guildId, to, amount);
            return paid;
        });
    }

    /// <summary>Apuesta en una sola transacción: cobra y, si hay premio, lo paga. Null si no hay saldo.</summary>
    public long? Bet(ulong guildId, ulong userId, long stake, long payout)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(stake);
        ArgumentOutOfRangeException.ThrowIfNegative(payout);
        return Transaction((c, t) => ReadScalar<long?>(c, t, """
            UPDATE members SET balance = balance - $s + $p
            WHERE guild_id = $g AND user_id = $u AND balance >= $s RETURNING balance
            """, ("s", stake), ("p", payout), ("g", guildId), ("u", userId)));
    }

    /// <summary>Marca el uso de /trabajar o /crimen si ha pasado el tiempo de espera.</summary>
    public (CooldownResult Result, TimeSpan Wait) TryUse(ulong guildId, ulong userId, string action, TimeSpan cooldown)
    {
        var column = action switch
        {
            "work" => "last_work",
            "crime" => "last_crime",
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };
        return Transaction((c, t) =>
        {
            Run(c, t, EnsureMember, ("g", guildId), ("u", userId));
            var last = ReadScalar<long>(c, t, $"SELECT {column} FROM members WHERE guild_id = $g AND user_id = $u",
                ("g", guildId), ("u", userId));
            var wait = last + (long)cooldown.TotalSeconds - Now;
            if (wait > 0) return (CooldownResult.Waiting, TimeSpan.FromSeconds(wait));
            Run(c, t, $"UPDATE members SET {column} = $now WHERE guild_id = $g AND user_id = $u",
                ("now", Now), ("g", guildId), ("u", userId));
            return (CooldownResult.Ready, TimeSpan.Zero);
        });
    }

    /// <summary>Recompensa diaria por día natural, con racha. Null si ya se cobró hoy.</summary>
    /// <param name="dayNumber">Día actual en la zona horaria del servidor (<see cref="DateOnly.DayNumber"/>).</param>
    public (long Amount, int Streak)? ClaimDaily(ulong guildId, ulong userId, int dayNumber, long baseAmount) =>
        Transaction<(long, int)?>((c, t) =>
        {
            Run(c, t, EnsureMember, ("g", guildId), ("u", userId));
            var last = ReadScalar<long>(c, t, "SELECT last_daily FROM members WHERE guild_id = $g AND user_id = $u",
                ("g", guildId), ("u", userId));
            if (last >= dayNumber) return null;

            var streak = last == dayNumber - 1
                ? 1 + ReadScalar<int>(c, t, "SELECT streak FROM members WHERE guild_id = $g AND user_id = $u",
                    ("g", guildId), ("u", userId))
                : 1;
            var amount = baseAmount + baseAmount * Math.Min(streak - 1, 10) / 10;   // +10 % por día, hasta el doble
            Run(c, t, """
                UPDATE members SET last_daily = $d, streak = $s, balance = balance + $a
                WHERE guild_id = $g AND user_id = $u
                """, ("d", (long)dayNumber), ("s", (long)streak), ("a", amount), ("g", guildId), ("u", userId));
            return (amount, streak);
        });

    private static int AddBalance(Microsoft.Data.Sqlite.SqliteConnection c, Microsoft.Data.Sqlite.SqliteTransaction t,
        ulong guildId, ulong userId, long amount)
    {
        Run(c, t, EnsureMember, ("g", guildId), ("u", userId));
        return Run(c, t, "UPDATE members SET balance = balance + $a WHERE guild_id = $g AND user_id = $u",
            ("a", amount), ("g", guildId), ("u", userId));
    }

    // ---- Avisos ----

    public int AddWarning(ulong guildId, ulong userId, ulong moderatorId, string reason) => Transaction((c, t) =>
    {
        Run(c, t, """
            INSERT INTO warnings (guild_id, user_id, moderator_id, reason, created_at) VALUES ($g, $u, $m, $r, $now)
            """, ("g", guildId), ("u", userId), ("m", moderatorId), ("r", reason), ("now", Now));
        return ReadScalar<int>(c, t, "SELECT COUNT(*) FROM warnings WHERE guild_id = $g AND user_id = $u",
            ("g", guildId), ("u", userId));
    });

    public List<(long Id, ulong ModeratorId, string Reason, long At)> GetWarnings(ulong guildId, ulong userId) =>
        Query("SELECT id, moderator_id, reason, created_at FROM warnings WHERE guild_id = $g AND user_id = $u ORDER BY id DESC LIMIT 25",
            r => (r.GetInt64(0), Id(r, 1), r.GetString(2), r.GetInt64(3)), ("g", guildId), ("u", userId));

    public bool RemoveWarning(ulong guildId, long id) =>
        Execute("DELETE FROM warnings WHERE guild_id = $g AND id = $id", ("g", guildId), ("id", id)) == 1;

    // ---- Cumpleaños ----

    public void SetBirthday(ulong guildId, ulong userId, int day, int month) =>
        Execute("""
            INSERT INTO birthdays VALUES ($g, $u, $m, $d)
            ON CONFLICT (guild_id, user_id) DO UPDATE SET month = $m, day = $d
            """, ("g", guildId), ("u", userId), ("m", (long)month), ("d", (long)day));

    public bool RemoveBirthday(ulong guildId, ulong userId) =>
        Execute("DELETE FROM birthdays WHERE guild_id = $g AND user_id = $u", ("g", guildId), ("u", userId)) == 1;

    public List<(ulong UserId, int Day, int Month)> GetBirthdays(ulong guildId) =>
        Query("SELECT user_id, day, month FROM birthdays WHERE guild_id = $g ORDER BY month, day",
            r => (Id(r, 0), r.GetInt32(1), r.GetInt32(2)), ("g", guildId));
}
