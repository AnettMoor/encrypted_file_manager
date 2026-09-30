using System.Security.Cryptography;
using System.Text;
using App.Application.Interfaces;

namespace App.Application.Services;

// Implements client-side column encryption following the SQL Server Always Encrypted pattern.
// Architecture (mirrors Always Encrypted):
// Column Master Key (CMK) — the 32-byte AES key stored outside the database (configuration / environment variable / key vault).
// Column Encryption Key (CEK) — derived per-value via a random 12-byte nonce so that the same plaintext always produces a different ciphertext (authenticated encryption, AES-256-GCM).

public sealed class ColumnEncryptionService : IColumnEncryptionService
{
    // Wire-format version byte — increment if the format ever changes.
    private const byte FormatVersion = 0x01;
    private const int NonceSize = 12;   // AES-GCM recommended nonce length
    private const int TagSize   = 16;   // AES-GCM authentication tag length

    private readonly byte[] _columnMasterKey;

    public ColumnEncryptionService(byte[] columnMasterKey)
    {
        if (columnMasterKey.Length != 32)
            throw new ArgumentException(
                "Column Master Key must be exactly 32 bytes (AES-256).",
                nameof(columnMasterKey));

        _columnMasterKey = columnMasterKey;
    }

    public string? Encrypt(string? plaintext)
    {
        if (plaintext is null) return null;

        var plaintextBytes = Encoding.UTF8.GetBytes(plaintext);

        // Generate a fresh random nonce for every value (randomised encryption).
        var nonce      = RandomNumberGenerator.GetBytes(NonceSize);
        var ciphertext = new byte[plaintextBytes.Length];
        var tag        = new byte[TagSize];

        using var aes = new AesGcm(_columnMasterKey, TagSize);
        aes.Encrypt(nonce, plaintextBytes, ciphertext, tag);

        // Pack: version | nonce | tag | ciphertext
        var packed = new byte[1 + NonceSize + TagSize + ciphertext.Length];
        packed[0] = FormatVersion;
        Buffer.BlockCopy(nonce,      0, packed, 1,                          NonceSize);
        Buffer.BlockCopy(tag,        0, packed, 1 + NonceSize,              TagSize);
        Buffer.BlockCopy(ciphertext, 0, packed, 1 + NonceSize + TagSize,    ciphertext.Length);

        return Convert.ToBase64String(packed);
    }

    public string? Decrypt(string? ciphertext)
    {
        if (ciphertext is null) return null;

        byte[] packed;
        try
        {
            packed = Convert.FromBase64String(ciphertext);
        }
        catch (FormatException ex)
        {
            throw new CryptographicException(
                "Column value is not valid Base64; it may not have been encrypted by this service.",
                ex);
        }

        // Minimum length: 1 (version) + 12 (nonce) + 16 (tag) + 0 (empty plaintext)
        if (packed.Length < 1 + NonceSize + TagSize)
            throw new CryptographicException("Encrypted column value is too short to be valid.");

        if (packed[0] != FormatVersion)
            throw new CryptographicException(
                $"Unsupported column encryption format version: 0x{packed[0]:X2}.");

        var nonce          = packed[1..(1 + NonceSize)];
        var tag            = packed[(1 + NonceSize)..(1 + NonceSize + TagSize)];
        var encryptedBytes = packed[(1 + NonceSize + TagSize)..];
        var plaintextBytes = new byte[encryptedBytes.Length];

        using var aes = new AesGcm(_columnMasterKey, TagSize);
        aes.Decrypt(nonce, encryptedBytes, tag, plaintextBytes);

        return Encoding.UTF8.GetString(plaintextBytes);
    }
}
