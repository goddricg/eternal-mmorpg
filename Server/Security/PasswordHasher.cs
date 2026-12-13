using System.Security.Cryptography;

namespace Eternal.Server.Security;

// Standard PBKDF2-HMAC-SHA256 password hashing with unique CSPRNG salt and constant-time comparison.
internal static class PasswordHasher
{
    private const string AlgorithmId = "pbkdf2-sha256";
    private const int DefaultIterations = 310_000;
    private const int SaltBytes = 16;
    private const int KeyBytes = 32;

    public static string Hash(string password)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(SaltBytes);
        byte[] key = Rfc2898DeriveBytes.Pbkdf2(password, salt, DefaultIterations, HashAlgorithmName.SHA256, KeyBytes);
        return $"{AlgorithmId}${DefaultIterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(key)}";
    }

    public static bool Verify(string password, string storedHash)
    {
        if (string.IsNullOrEmpty(password) || string.IsNullOrEmpty(storedHash))
            return false;
        var parts = storedHash.Split('$');
        if (parts.Length != 4 || parts[0] != AlgorithmId)
            return false;
        if (!int.TryParse(parts[1], out int iterations) || iterations < 10_000 || iterations > 2_000_000)
            return false;
        byte[] salt, expected;
        try
        {
            salt = Convert.FromBase64String(parts[2]);
            expected = Convert.FromBase64String(parts[3]);
        }
        catch (FormatException)
        {
            return false;
        }
        if (salt.Length < 8 || expected.Length < 16)
            return false;
        byte[] actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }
}
