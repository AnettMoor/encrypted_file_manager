namespace App.Application.DTOs;

public class FileDto
{
    public Guid Id { get; set; }
    public Guid AppUserId { get; set; }
    public string FileName { get; set; } = default!;
    
}

public class CreateFileDto
{
    public Guid Id { get; set; }
    public Guid AppUserId { get; set; }
    public Guid FileId { get; set; }
}

public class UpdateFileDto
{
    public Guid Id { get; set; }
    public Guid AppUserId { get; set; }
    public Guid FileId { get; set; }
}

public class DeleteFileDto
{
    public Guid Id { get; set; }
    public Guid AppUserId { get; set; }
}