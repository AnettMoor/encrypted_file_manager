namespace App.Application.Interfaces;

public interface IEncryptionService
{
    EncryptionResult Encrypt(string value);

    EncryptionResult Encrypt(byte[] value);

    string Decrypt(
        byte[] ciphertext,
        byte[] nonce,
        byte[] tag);

    byte[] DecryptBytes(
        byte[] ciphertext,
        byte[] nonce,
        byte[] tag);
}