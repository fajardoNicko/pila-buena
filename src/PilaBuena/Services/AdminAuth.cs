using PilaBuena.Data;

namespace PilaBuena.Services;

public sealed class AdminAuth
{
    private readonly PilaDb _db;
    public AdminAuth(PilaDb db) => _db = db;

    public bool Verify(string? username, string? password)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password)) return false;
        using var conn = _db.Open();
        var hash = PilaDb.Scalar<string>(conn, null, "SELECT password_hash FROM admins WHERE username = $u", ("$u", username.Trim()));
        if (string.IsNullOrEmpty(hash)) return false;
        try { return BCrypt.Net.BCrypt.Verify(password, hash); }
        catch (BCrypt.Net.SaltParseException) { return false; }
    }
}
