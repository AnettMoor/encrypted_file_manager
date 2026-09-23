using App.Application.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace App.Infrastructure.Services;

/// <summary>
/// Stores encrypted file bytes on the local file system.
/// Files are written as opaque binary blobs — no plaintext ever touches disk.
/// The storage root is configured via "FileStorage:BasePath" in appsettings.
/// </summary>
public class LocalFileStorageService : IFileStorageService
{
    private readonly string _basePath;
    private readonly ILogger<LocalFileStorageService> _logger;

    public LocalFileStorageService(
        IConfiguration configuration,
        ILogger<LocalFileStorageService> logger)
    {
        _logger = logger;

        var configured = configuration.GetValue<string>("FileStorage:BasePath");

        _basePath = string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(Directory.GetCurrentDirectory(), "encrypted_storage")
            : configured;

        Directory.CreateDirectory(_basePath);
    }

    public async Task WriteAsync(
        string storageKey,
        byte[] encryptedBytes,
        CancellationToken ct = default)
    {
        var path = BuildPath(storageKey);

        // Ensure the directory exists (storageKey may contain path separators)
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        await File.WriteAllBytesAsync(path, encryptedBytes, ct);

        _logger.LogDebug("Wrote {Bytes} encrypted bytes to {StorageKey}", encryptedBytes.Length, storageKey);
    }

    public async Task<byte[]?> ReadAsync(
        string storageKey,
        CancellationToken ct = default)
    {
        var path = BuildPath(storageKey);

        if (!File.Exists(path))
        {
            _logger.LogWarning("Encrypted file not found for storage key {StorageKey}", storageKey);
            return null;
        }

        var bytes = await File.ReadAllBytesAsync(path, ct);

        _logger.LogDebug("Read {Bytes} encrypted bytes from {StorageKey}", bytes.Length, storageKey);

        return bytes;
    }

    public Task DeleteAsync(
        string storageKey,
        CancellationToken ct = default)
    {
        var path = BuildPath(storageKey);

        if (File.Exists(path))
        {
            File.Delete(path);
            _logger.LogDebug("Deleted encrypted file for storage key {StorageKey}", storageKey);
        }

        return Task.CompletedTask;
    }

    // ──────────────────────────────────────────────
    // Private helpers
    // ──────────────────────────────────────────────

    private string BuildPath(string storageKey)
    {
        // Sanitise the key so it cannot escape the base directory
        var safeName = Path.GetFileName(storageKey);
        return Path.Combine(_basePath, safeName);
    }
}
