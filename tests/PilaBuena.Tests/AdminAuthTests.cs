using PilaBuena.Data;
using PilaBuena.Services;

namespace PilaBuena.Tests;

public sealed class AdminAuthTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pila-auth-" + Guid.NewGuid().ToString("N"));
    private readonly PilaDb _db;

    public AdminAuthTests()
    {
        _db = new PilaDb(Path.Combine(_dir, "pila_buena.db"));
        _db.EnsureCreated("admin", "Handaan@2026");
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public void Admin_password_is_stored_as_bcrypt_hash_and_verifies()
    {
        using (var conn = _db.Open())
        {
            var hash = PilaDb.Scalar<string>(conn, null, "SELECT password_hash FROM admins WHERE username = 'admin'");
            Assert.StartsWith("$2", hash);
            Assert.DoesNotContain("Handaan@2026", hash);
        }
        var auth = new AdminAuth(_db);
        Assert.True(auth.Verify("admin", "Handaan@2026"));
        Assert.True(auth.Verify(" admin ", "Handaan@2026"));
        Assert.False(auth.Verify("admin", "handaan@2026"));
        Assert.False(auth.Verify("nobody", "Handaan@2026"));
        Assert.False(auth.Verify("", ""));
    }

    [Fact]
    public void Ensure_created_is_idempotent_and_keeps_one_admin_and_seed()
    {
        _db.EnsureCreated("admin", "another-password");
        using var conn = _db.Open();
        Assert.Equal(1, PilaDb.Scalar<long>(conn, null, "SELECT COUNT(*) FROM admins"));
        Assert.Equal(8, PilaDb.Scalar<long>(conn, null, "SELECT COUNT(*) FROM products"));
        Assert.True(new AdminAuth(_db).Verify("admin", "Handaan@2026"));
    }
}
