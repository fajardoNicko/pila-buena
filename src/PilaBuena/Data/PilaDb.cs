using Microsoft.Data.Sqlite;

namespace PilaBuena.Data;

public sealed class PilaDb
{
    public string DatabasePath { get; }
    private readonly string _connectionString;

    public PilaDb(string databasePath)
    {
        DatabasePath = Path.GetFullPath(databasePath);
        Directory.CreateDirectory(Path.GetDirectoryName(DatabasePath)!);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
        }.ToString();
    }

    public SqliteConnection Open()
    {
        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA foreign_keys = ON; PRAGMA journal_mode = WAL; PRAGMA busy_timeout = 5000;";
        cmd.ExecuteNonQuery();
        return conn;
    }

    public static string Now() => DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");

    public void EnsureCreated(string adminUser, string adminPassword)
    {
        using var conn = Open();
        using var tx = conn.BeginTransaction();
        Exec(conn, tx, Schema);
        if (Scalar<long>(conn, tx, "SELECT COUNT(*) FROM products") == 0) Seed.Run(conn, tx);
        if (Scalar<long>(conn, tx, "SELECT COUNT(*) FROM admins") == 0)
        {
            Exec(conn, tx, "INSERT INTO admins (username, password_hash, created_at, updated_at) VALUES ($u, $h, $n, $n)",
                ("$u", adminUser), ("$h", BCrypt.Net.BCrypt.HashPassword(adminPassword, workFactor: 11)), ("$n", Now()));
        }
        tx.Commit();
    }

    public static int Exec(SqliteConnection conn, SqliteTransaction? tx, string sql, params (string name, object? value)[] args)
    {
        using var cmd = Command(conn, tx, sql, args);
        return cmd.ExecuteNonQuery();
    }

    public static T Scalar<T>(SqliteConnection conn, SqliteTransaction? tx, string sql, params (string name, object? value)[] args)
    {
        using var cmd = Command(conn, tx, sql, args);
        var result = cmd.ExecuteScalar();
        if (result is null || result is DBNull) return default!;
        return (T)Convert.ChangeType(result, typeof(T));
    }

    public static SqliteCommand Command(SqliteConnection conn, SqliteTransaction? tx, string sql, params (string name, object? value)[] args)
    {
        var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return cmd;
    }

    public const string Schema = """
        CREATE TABLE IF NOT EXISTS customers (
            customer_id  INTEGER PRIMARY KEY AUTOINCREMENT,
            name         TEXT NOT NULL,
            contact_no   TEXT NOT NULL UNIQUE,
            address      TEXT NOT NULL,
            created_at   TEXT NOT NULL,
            updated_at   TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS products (
            product_id       INTEGER PRIMARY KEY AUTOINCREMENT,
            name             TEXT    NOT NULL UNIQUE COLLATE NOCASE,
            price            REAL    NOT NULL CHECK (price > 0),
            stock_qty        INTEGER NOT NULL DEFAULT 0 CHECK (stock_qty >= 0),
            low_stock_level  INTEGER NOT NULL DEFAULT 3 CHECK (low_stock_level >= 0),
            icon             TEXT    NOT NULL DEFAULT 'package',
            created_at       TEXT    NOT NULL,
            updated_at       TEXT    NOT NULL
        );

        CREATE TABLE IF NOT EXISTS orders (
            order_id        INTEGER PRIMARY KEY AUTOINCREMENT,
            transaction_no  TEXT    NOT NULL UNIQUE,
            customer_id     INTEGER NOT NULL REFERENCES customers(customer_id),
            customer_name   TEXT    NOT NULL,
            contact_no      TEXT    NOT NULL,
            address         TEXT    NOT NULL,
            total_sale      REAL    NOT NULL CHECK (total_sale >= 0),
            status          TEXT    NOT NULL DEFAULT 'On Process' CHECK (status IN ('On Process', 'Done', 'Claimed', 'Cancelled')),
            order_date      TEXT    NOT NULL,
            done_at         TEXT    NULL,
            claimed_at      TEXT    NULL,
            cancelled_at    TEXT    NULL,
            created_at      TEXT    NOT NULL,
            updated_at      TEXT    NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_orders_customer ON orders(customer_id);
        CREATE INDEX IF NOT EXISTS ix_orders_status_date ON orders(status, order_date);

        CREATE TABLE IF NOT EXISTS order_items (
            order_item_id  INTEGER PRIMARY KEY AUTOINCREMENT,
            order_id       INTEGER NOT NULL REFERENCES orders(order_id) ON DELETE CASCADE,
            product_id     INTEGER NOT NULL REFERENCES products(product_id),
            product_name   TEXT    NOT NULL,
            qty            INTEGER NOT NULL CHECK (qty > 0),
            unit_price     REAL    NOT NULL CHECK (unit_price >= 0),
            served         INTEGER NOT NULL DEFAULT 0 CHECK (served IN (0, 1)),
            served_at      TEXT    NULL,
            created_at     TEXT    NOT NULL,
            updated_at     TEXT    NOT NULL,
            UNIQUE (order_id, product_id)
        );
        CREATE INDEX IF NOT EXISTS ix_order_items_product ON order_items(product_id);

        CREATE TABLE IF NOT EXISTS queue_entries (
            entry_id      INTEGER PRIMARY KEY AUTOINCREMENT,
            product_id    INTEGER NOT NULL REFERENCES products(product_id),
            order_id      INTEGER NOT NULL REFERENCES orders(order_id) ON DELETE CASCADE,
            qty           INTEGER NOT NULL CHECK (qty > 0),
            queued_at     TEXT    NOT NULL,
            served_at     TEXT    NULL,
            cancelled_at  TEXT    NULL,
            created_at    TEXT    NOT NULL,
            updated_at    TEXT    NOT NULL,
            UNIQUE (product_id, order_id)
        );
        CREATE INDEX IF NOT EXISTS ix_queue_waiting ON queue_entries(product_id, served_at, cancelled_at, queued_at, entry_id);
        CREATE INDEX IF NOT EXISTS ix_queue_order ON queue_entries(order_id);

        CREATE TABLE IF NOT EXISTS stock_log (
            log_id      INTEGER PRIMARY KEY AUTOINCREMENT,
            product_id  INTEGER NOT NULL REFERENCES products(product_id),
            order_id    INTEGER NULL REFERENCES orders(order_id),
            change_qty  INTEGER NOT NULL,
            reason      TEXT    NOT NULL,
            logged_at   TEXT    NOT NULL,
            created_at  TEXT    NOT NULL,
            updated_at  TEXT    NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_stock_log_product ON stock_log(product_id);

        CREATE TABLE IF NOT EXISTS admins (
            admin_id       INTEGER PRIMARY KEY AUTOINCREMENT,
            username       TEXT NOT NULL UNIQUE,
            password_hash  TEXT NOT NULL,
            created_at     TEXT NOT NULL,
            updated_at     TEXT NOT NULL
        );
        """;
}
