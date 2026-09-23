namespace App.Application.Interfaces;

public class EncryptionResult
{
    public byte[] Ciphertext { get; init; } = null!;
    public byte[] Nonce { get; init; } = null!;
    public byte[] Tag { get; init; } = null!;
}