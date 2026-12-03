using Microsoft.Data.Sqlite;

namespace PilaBuena.Data;

internal static class Seed
{
    private static readonly (string Name, decimal Price, int Stock, int Low, string Icon)[] Products =
    {
        ("Spaghetti", 120, 8, 3, "utensils"),
        ("Christmas Ham", 850, 4, 2, "ham"),
        ("Queso de Bola", 400, 5, 2, "circle-dot"),
        ("Fruit Salad", 180, 6, 2, "cherry"),
        ("Leche Flan", 200, 6, 2, "cake-slice"),
        ("Lechon Belly", 1200, 3, 1, "beef"),
        ("Embutido", 250, 10, 3, "sandwich"),
        ("Bibingka", 150, 7, 2, "cookie"),
    };

    public static void Run(SqliteConnection conn, SqliteTransaction tx)
    {
        var now = PilaDb.Now();
        foreach (var p in Products)
        {
            long id = PilaDb.Scalar<long>(conn, tx,
                """
                INSERT INTO products (name, price, stock_qty, low_stock_level, icon, created_at, updated_at)
                VALUES ($n, $p, $s, $l, $i, $t, $t); SELECT last_insert_rowid();
                """,
                ("$n", p.Name), ("$p", p.Price), ("$s", p.Stock), ("$l", p.Low), ("$i", p.Icon), ("$t", now));
            PilaDb.Exec(conn, tx,
                "INSERT INTO stock_log (product_id, change_qty, reason, logged_at, created_at, updated_at) VALUES ($id, $q, 'Opening stock', $t, $t, $t)",
                ("$id", id), ("$q", p.Stock), ("$t", now));
        }
    }
}
