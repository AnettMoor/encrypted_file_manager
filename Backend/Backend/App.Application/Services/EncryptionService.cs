using System.Security.Cryptography;
using System.Text;
using App.Application.Interfaces;

namespace App.Application.Services;

public class EncryptionService : IEncryptionService
{
    private readonly byte[] _key;

    public EncryptionService(byte[] key)
    {
        if (key.Length != 32)
            throw new ArgumentException(
                "AES-256 requires a 32-byte key.",
                nameof(key));

        _key = key;
    }

    public EncryptionResult Encrypt(string value)
    {
        var plaintext = Encoding.UTF8.GetBytes(value);

        return Encrypt(plaintext);
    }

    public EncryptionResult Encrypt(byte[] value)
    {
        const int nonceSize = 12;
        const int tagSize = 16;

        var nonce = RandomNumberGenerator.GetBytes(nonceSize);
        var ciphertext = new byte[value.Length];
        var tag = new byte[tagSize];

        using var aes = new AesGcm(_key, tagSize);

        aes.Encrypt(
            nonce,
            value,
            ciphertext,
            tag);

        return new EncryptionResult
        {
            Ciphertext = ciphertext,
            Nonce = nonce,
            Tag = tag
        };
    }

    public string Decrypt(
        byte[] ciphertext,
        byte[] nonce,
        byte[] tag)
    {
        var plaintext = DecryptBytes(
            ciphertext,
            nonce,
            tag);

        return Encoding.UTF8.GetString(plaintext);
    }

    public byte[] DecryptBytes(
        byte[] ciphertext,
        byte[] nonce,
        byte[] tag)
    {
        var plaintext = new byte[ciphertext.Length];

        using var aes = new AesGcm(_key, tag.Length);

        aes.Decrypt(
            nonce,
            ciphertext,
            tag,
            plaintext);

        return plaintext;
    }
}