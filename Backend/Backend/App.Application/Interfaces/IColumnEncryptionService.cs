namespace App.Application.Interfaces;

// Client-side column encryption service — mirrors the SQL Server Always Encrypted pattern.
// Data is encrypted in the application (client) before it is sent to the database,
//  so it is encrypted on the network, in server memory, and on disk.
// Only the application that holds the Column Master Key can decrypt the values.

public interface IColumnEncryptionService
{

    // Encrypts a plaintext string value and returns a Base64-encoded ciphertext
    // that is safe to store in any text column.
    string? Encrypt(string? plaintext);
    string? Decrypt(string? ciphertext);
}
