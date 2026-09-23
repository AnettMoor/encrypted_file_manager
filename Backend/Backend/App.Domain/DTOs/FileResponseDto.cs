namespace App.Domain.DTOs;

/// <summary>
/// Response DTO for file metadata returned to the client.
/// Never exposes encrypted bytes or internal storage keys.
/// </summary>
public class FileResponseDto
{
    public Guid Id { get; set; }
    public string FileName { get; set; } = default!;
    public long FileSize { get; set; }
    public string ContentType { get; set; } = default!;
    public DateTime? CreatedAt { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public bool IsDeleted { get; set; }
}
