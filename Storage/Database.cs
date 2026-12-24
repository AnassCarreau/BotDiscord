using Microsoft.Data.Sqlite;

namespace DiscordServerSetup.Storage;

/// <summary>Acceso a SQLite. Cada operación usa su propia conexión del pool, así que es seguro entre hilos.</summary>
public sealed partial class Database
{
    private readonly string _connectionString;

    public Database(string path)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        _connectionString = new SqliteConnectionStringBuilder { DataSource = path, DefaultTimeout = 10 }.ToString();
        using var connection = Open();
        Run(connection, null, "PRAGMA journal_mode = WAL");
        Run(connection, null, Schema);
    }

    private const string Schema = """
        CREATE TABLE IF NOT EXISTS guilds (
            guild_id INTEGER PRIMARY KEY, template TEXT NOT NULL, state TEXT NOT NULL, updated_at INTEGER NOT NULL);
        CREATE TABLE IF NOT EXISTS resources (
            guild_id INTEGER NOT NULL, kind TEXT NOT NULL, key TEXT NOT NULL, discord_id INTEGER NOT NULL, extra TEXT,
            PRIMARY KEY (guild_id, kind, key));
        CREATE TABLE IF NOT EXISTS members (
            guild_id INTEGER NOT NULL, user_id INTEGER NOT NULL,
            xp INTEGER NOT NULL DEFAULT 0, last_xp INTEGER NOT NULL DEFAULT 0,
            balance INTEGER NOT NULL DEFAULT 0 CHECK (balance >= 0),
            last_daily INTEGER NOT NULL DEFAULT 0, streak INTEGER NOT NULL DEFAULT 0,
            last_work INTEGER NOT NULL DEFAULT 0, last_crime INTEGER NOT NULL DEFAULT 0,
            PRIMARY KEY (guild_id, user_id));
        CREATE INDEX IF NOT EXISTS ix_members_xp ON members (guild_id, xp DESC);
        CREATE INDEX IF NOT EXISTS ix_members_balance ON members (guild_id, balance DESC);
        CREATE TABLE IF NOT EXISTS warnings (
            id INTEGER PRIMARY KEY AUTOINCREMENT, guild_id INTEGER NOT NULL, user_id INTEGER NOT NULL,
            moderator_id INTEGER NOT NULL, reason TEXT NOT NULL, created_at INTEGER NOT NULL);
        CREATE INDEX IF NOT EXISTS ix_warnings_user ON warnings (guild_id, user_id);
        CREATE TABLE IF NOT EXISTS tickets (
            id INTEGER PRIMARY KEY AUTOINCREMENT, guild_id INTEGER NOT NULL, user_id INTEGER NOT NULL,
            type TEXT NOT NULL, channel_id INTEGER, is_open INTEGER NOT NULL DEFAULT 1, opened_at INTEGER NOT NULL);
        CREATE UNIQUE INDEX IF NOT EXISTS ux_tickets_open ON tickets (guild_id, user_id) WHERE is_open = 1;
        CREATE TABLE IF NOT EXISTS temp_voice (
            channel_id INTEGER PRIMARY KEY, guild_id INTEGER NOT NULL, owner_id INTEGER NOT NULL);
        CREATE TABLE IF NOT EXISTS giveaways (
            id INTEGER PRIMARY KEY AUTOINCREMENT, guild_id INTEGER NOT NULL, channel_id INTEGER NOT NULL,
            message_id INTEGER, host_id INTEGER NOT NULL, prize TEXT NOT NULL, winners INTEGER NOT NULL,
            ends_at INTEGER NOT NULL, is_open INTEGER NOT NULL DEFAULT 1);
        CREATE TABLE IF NOT EXISTS giveaway_entries (
            giveaway_id INTEGER NOT NULL, user_id INTEGER NOT NULL, PRIMARY KEY (giveaway_id, user_id));
        CREATE TABLE IF NOT EXISTS birthdays (
            guild_id INTEGER NOT NULL, user_id INTEGER NOT NULL, month INTEGER NOT NULL, day INTEGER NOT NULL,
            PRIMARY KEY (guild_id, user_id));
        CREATE TABLE IF NOT EXISTS published (
            guild_id INTEGER NOT NULL, feed TEXT NOT NULL, key TEXT NOT NULL, created_at INTEGER NOT NULL,
            PRIMARY KEY (guild_id, feed, key));
        CREATE TABLE IF NOT EXISTS counters (
            guild_id INTEGER NOT NULL, name TEXT NOT NULL, value INTEGER NOT NULL, PRIMARY KEY (guild_id, name));
        """;

    public static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

    private int Execute(string sql, params (string Name, object? Value)[] args)
    {
        using var connection = Open();
        return Run(connection, null, sql, args);
    }

    private T? Scalar<T>(string sql, params (string Name, object? Value)[] args)
    {
        using var connection = Open();
        return ReadScalar<T>(connection, null, sql, args);
    }

    private List<T> Query<T>(string sql, Func<SqliteDataReader, T> map, params (string Name, object? Value)[] args)
    {
        using var connection = Open();
        using var command = Prepare(connection, null, sql, args);
        using var reader = command.ExecuteReader();
        var rows = new List<T>();
        while (reader.Read()) rows.Add(map(reader));
        return rows;
    }

    /// <summary>Transacción de escritura: BEGIN IMMEDIATE evita que dos operaciones lean el mismo saldo.</summary>
    private T Transaction<T>(Func<SqliteConnection, SqliteTransaction, T> work)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        var result = work(connection, transaction);
        transaction.Commit();
        return result;
    }

    private static int Run(SqliteConnection c, SqliteTransaction? t, string sql, params (string, object?)[] args)
    {
        using var command = Prepare(c, t, sql, args);
        return command.ExecuteNonQuery();
    }

    private static T? ReadScalar<T>(SqliteConnection c, SqliteTransaction? t, string sql, params (string, object?)[] args)
    {
        using var command = Prepare(c, t, sql, args);
        var value = command.ExecuteScalar();
        return value is null or DBNull ? default : (T)Convert.ChangeType(value, Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T));
    }

    private static SqliteCommand Prepare(SqliteConnection c, SqliteTransaction? t, string sql, (string Name, object? Value)[] args)
    {
        var command = c.CreateCommand();
        command.Transaction = t;
        command.CommandText = sql;
        foreach (var (name, value) in args)
            command.Parameters.AddWithValue("$" + name, value switch
            {
                null => DBNull.Value,
                ulong id => (long)id,   // los snowflakes caben en 63 bits
                bool b => b ? 1L : 0L,
                _ => value
            });
        return command;
    }

    private static ulong Id(SqliteDataReader r, int column) => (ulong)r.GetInt64(column);
}
