using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using App.Domain.Identity;
using Konscious.Security.Cryptography;
using Microsoft.AspNetCore.Identity;

namespace App.Infrastructure.Services;

// Argon2id password hashing for ASP.NET Identity (A04: Cryptographic Failures).
// Hashes are stored in the standard PHC string format:
//   $argon2id$v=19$m=19456,t=2,p=1$<salt>$<hash>
// Hashes created before the switch (Identity's PBKDF2 format) still verify, and Identity
// re-hashes them with Argon2id on the user's next successful login (SuccessRehashNeeded).
public sealed class Argon2idPasswordHasher : IPasswordHasher<AppUser>
{
    // OWASP Password Storage Cheat Sheet baseline for Argon2id: 19 MiB memory, 2 passes, 1 lane.
    private const int MemoryKib = 19 * 1024;
    private const int Iterations = 2;
    private const int Parallelism = 1;
    private const int SaltSize = 16;
    private const int HashSize = 32;
    private const string Prefix = "$argon2id$v=19$";

    // Upper bound on stored parameters, so a tampered hash cannot make verification allocate
    // arbitrary amounts of memory or CPU.
    private const int MaxMemoryKib = 1024 * 1024;
    private const int MaxIterations = 10;
    private const int MaxParallelism = 16;

    private readonly PasswordHasher<AppUser> _legacyHasher = new();

    public string HashPassword(AppUser user, string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = Compute(password, salt, MemoryKib, Iterations, Parallelism, HashSize);

        return $"{Prefix}m={MemoryKib},t={Iterations},p={Parallelism}${ToB64(salt)}${ToB64(hash)}";
    }

    public PasswordVerificationResult VerifyHashedPassword(
        AppUser user, string hashedPassword, string providedPassword)
    {
        if (!hashedPassword.StartsWith("$argon2", StringComparison.Ordinal))
        {
            var legacy = _legacyHasher.VerifyHashedPassword(user, hashedPassword, providedPassword);
            return legacy == PasswordVerificationResult.Failed
                ? PasswordVerificationResult.Failed
                : PasswordVerificationResult.SuccessRehashNeeded;
        }

        if (!TryParse(hashedPassword, out var memoryKib, out var iterations, out var parallelism,
                out var salt, out var expected))
            return PasswordVerificationResult.Failed;

        var actual = Compute(providedPassword, salt, memoryKib, iterations, parallelism, expected.Length);

        if (!CryptographicOperations.FixedTimeEquals(actual, expected))
            return PasswordVerificationResult.Failed;

        return memoryKib == MemoryKib && iterations == Iterations && parallelism == Parallelism
            ? PasswordVerificationResult.Success
            : PasswordVerificationResult.SuccessRehashNeeded;
    }

    private static byte[] Compute(
        string password, byte[] salt, int memoryKib, int iterations, int parallelism, int length)
    {
        using var argon2 = new Argon2id(Encoding.UTF8.GetBytes(password))
        {
            Salt = salt,
            MemorySize = memoryKib,
            Iterations = iterations,
            DegreeOfParallelism = parallelism
        };
        return argon2.GetBytes(length);
    }

    private static bool TryParse(
        string phc, out int memoryKib, out int iterations, out int parallelism,
        out byte[] salt, out byte[] hash)
    {
        memoryKib = iterations = parallelism = 0;
        salt = hash = [];

        // "", "argon2id", "v=19", "m=..,t=..,p=..", salt, hash
        var parts = phc.Split('$');
        if (parts.Length != 6 || parts[1] != "argon2id" || parts[2] != "v=19")
            return false;

        foreach (var param in parts[3].Split(','))
        {
            var kv = param.Split('=', 2);
            if (kv.Length != 2 ||
                !int.TryParse(kv[1], NumberStyles.None, CultureInfo.InvariantCulture, out var value))
                return false;

            switch (kv[0])
            {
                case "m": memoryKib = value; break;
                case "t": iterations = value; break;
                case "p": parallelism = value; break;
                default: return false;
            }
        }

        if (memoryKib is < 8 or > MaxMemoryKib ||
            iterations is < 1 or > MaxIterations ||
            parallelism is < 1 or > MaxParallelism)
            return false;

        try
        {
            salt = FromB64(parts[4]);
            hash = FromB64(parts[5]);
        }
        catch (FormatException)
        {
            return false;
        }

        return salt.Length >= 8 && hash.Length >= 16;
    }

    // PHC strings use standard Base64 without padding.
    private static string ToB64(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=');

    private static byte[] FromB64(string value) =>
        Convert.FromBase64String(value.PadRight(value.Length + (4 - value.Length % 4) % 4, '='));
}
