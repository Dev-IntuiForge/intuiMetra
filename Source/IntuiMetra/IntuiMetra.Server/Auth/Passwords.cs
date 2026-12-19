using System.Security.Cryptography;

namespace IntuiMetra.Server.Auth;

/// <summary>
/// Password hashes for <c>metra.app_user.credential</c> (§7.3, O34): PBKDF2 with SHA-256, a
/// random salt and a high iteration count, stored as <c>pbkdf2-sha256$iterations$salt$hash</c>.
/// Passwords are never logged or stored in plain text.
/// </summary>
public static class Passwords
{
    private const int Iterations = 210_000, SaltBytes = 16, HashBytes = 32;

    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, HashBytes);
        return $"pbkdf2-sha256${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public static bool Verify(string password, string? stored)
    {
        var p = stored?.Split('$');
        if (p is not { Length: 4 } || p[0] != "pbkdf2-sha256" || !int.TryParse(p[1], out var it)) return false;
        try
        {
            var salt = Convert.FromBase64String(p[2]);
            var expected = Convert.FromBase64String(p[3]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, it, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException) { return false; }
    }

    /// <summary>A spike rule; the real policy comes with user management (M16).</summary>
    public static string? Problem(string? password) =>
        string.IsNullOrEmpty(password) || password.Length < 8 ? "Use at least 8 characters." : null;
}
