namespace App.Application.Interfaces;

/// <summary>
/// Abstraction for persisting and retrieving encrypted file bytes.
/// The storage layer never sees plaintext — it only handles opaque byte arrays.
/// </summary>
public interface IFileStorageService
{
    /// <summary>
    /// Writes encrypted file bytes to storage under the given key.
    /// </summary>
    Task WriteAsync(string storageKey, byte[] encryptedBytes, CancellationToken ct = default);

    /// <summary>
    /// Reads encrypted file bytes from storage by key.
    /// Returns null if the file does not exist.
    /// </summary>
    Task<byte[]?> ReadAsync(string storageKey, CancellationToken ct = default);

    /// <summary>
    /// Overwrites and permanently deletes the stored file bytes for the given key.
    /// </summary>
    Task DeleteAsync(string storageKey, CancellationToken ct = default);
}
