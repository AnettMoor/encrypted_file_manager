using App.Application.Interfaces;
using App.Domain.DTOs;
using App.Domain.Entities;
using Base.Helpers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WebApp.Middleware;

namespace WebApp.ApiControllers;

[ApiController]
[Route("api/v{version:apiVersion}/[controller]")]
[Authorize(AuthenticationSchemes = Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerDefaults.AuthenticationScheme)]
public class FilesController : ControllerBase
{
    private readonly IFileService _fileService;
    private readonly IEncryptionService _encryptionService;
    private readonly ILogger<FilesController> _logger;
    private readonly ISecurityEventLogger _securityLogger;

    public FilesController(
        ILogger<FilesController> logger,
        IFileService fileService,
        IEncryptionService encryptionService,
        ISecurityEventLogger securityLogger)
    {
        _logger = logger;
        _fileService = fileService;
        _encryptionService = encryptionService;
        _securityLogger = securityLogger;
    }

    private Guid? GetCurrentUserId() => User.GetUserId();

    private string SourceIp =>
        HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    private string? CorrelationId =>
        HttpContext.GetCorrelationId();

    private FileResponseDto ToDto(FileEntity file)
    {
        var fileName = _encryptionService.Decrypt(
            file.EncryptedFileName,
            file.FileNameNonce,
            file.FileNameTag);

        return new FileResponseDto
        {
            Id = file.Id,
            FileName = fileName,
            FileSize = file.FileSize,
            ContentType = file.ContentType,
            CreatedAt = file.CreatedAt,
            CreatedBy = file.CreatedBy,
            UpdatedAt = file.UpdatedAt,
            IsDeleted = file.IsDeleted
        };
    }

    // GET: api/v1/Files
    // GET: api/v1/Files?search=example
    [HttpGet]
    public async Task<ActionResult<IEnumerable<FileResponseDto>>> GetFiles(
        [FromQuery] string? search)
    {
        var userId = GetCurrentUserId();

        if (userId == null)
            return Unauthorized();

        IEnumerable<FileEntity> files;

        if (string.IsNullOrWhiteSpace(search))
        {
            files = await _fileService.GetAllAsync(userId.Value);
        }
        else
        {
            files = await _fileService.SearchByNameAsync(
                search,
                userId.Value);
        }

        return Ok(files.Select(ToDto));
    }

    // GET: api/v1/Files/{id}
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<FileResponseDto>> Get(Guid id)
    {
        var userId = GetCurrentUserId();

        if (userId == null)
            return Unauthorized();

        var file = await _fileService.GetByIdAsync(id, userId.Value);

        if (file == null)
        {
            _securityLogger.LogFileOperation(
                "FileAccessDenied",
                fileId: id,
                userId: userId.Value,
                correlationId: CorrelationId,
                sourceIp: SourceIp,
                outcome: "Denied");

            return NotFound();
        }

        return Ok(ToDto(file));
    }

    [HttpGet("{id:guid}/download")]
    public async Task<IActionResult> Download(Guid id)
    {
        var userId = GetCurrentUserId();

        if (userId == null)
            return Unauthorized();

        var result = await _fileService.DownloadAsync(id, userId.Value);

        if (result == null)
        {
            _securityLogger.LogFileOperation(
                "FileAccessDenied",
                fileId: id,
                userId: userId.Value,
                correlationId: CorrelationId,
                sourceIp: SourceIp,
                outcome: "Denied");

            return NotFound();
        }

        var (decryptedBytes, contentType, fileName) = result.Value;

        // Sanitise the filename for the Content-Disposition header only — never log it.
        var safeFileName = Path.GetFileName(fileName);

        _securityLogger.LogFileOperation(
            "FileDownloaded",
            fileId: id,
            userId: userId.Value,
            correlationId: CorrelationId,
            sourceIp: SourceIp,
            outcome: "Success",
            fileSizeBytes: decryptedBytes.LongLength);

        return File(decryptedBytes, contentType, safeFileName);
    }

    // GET: api/v1/Files/deleted
    [HttpGet("deleted")]
    public async Task<ActionResult<IEnumerable<FileResponseDto>>> GetDeleted()
    {
        var userId = GetCurrentUserId();

        if (userId == null)
            return Unauthorized();

        var files = await _fileService.GetAllDeletedAsync(userId.Value);

        return Ok(files.Select(ToDto));
    }

    // POST: api/v1/Files
    [HttpPost]
    public async Task<ActionResult<FileResponseDto>> Create(
        [FromForm] IFormFile file)
    {
        var userId = GetCurrentUserId();

        if (userId == null)
            return Unauthorized();

        if (file == null || file.Length == 0)
            return BadRequest("File is required.");

        using var memoryStream = new MemoryStream();

        await file.CopyToAsync(memoryStream);

        var fileContent = memoryStream.ToArray();

        var storageKey = Guid.NewGuid().ToString();

        var createdBy = userId.Value.ToString();

        var result = await _fileService.CreateAsync(
            userId.Value,
            file.FileName,
            fileContent,
            file.ContentType,
            storageKey,
            createdBy);

        // Log file ID and size only — never log filename or content.
        _securityLogger.LogFileOperation(
            "FileUploaded",
            fileId: result.Id,
            userId: userId.Value,
            correlationId: CorrelationId,
            sourceIp: SourceIp,
            outcome: "Success",
            fileSizeBytes: file.Length);

        return CreatedAtAction(
            nameof(Get),
            new { id = result.Id },
            ToDto(result));
    }

    // PUT: api/v1/Files/{id}
    [HttpPut("{id:guid}")]
    public async Task<ActionResult<FileResponseDto>> Update(
        Guid id,
        IFormFile file)
    {
        var userId = GetCurrentUserId();

        if (userId == null)
            return Unauthorized();

        if (file == null || file.Length == 0)
            return BadRequest("File is required.");

        using var memoryStream = new MemoryStream();

        await file.CopyToAsync(memoryStream);

        var fileContent = memoryStream.ToArray();

        try
        {
            var result = await _fileService.UpdateAsync(
                id,
                userId.Value,
                file.FileName,
                fileContent,
                file.ContentType,
                userId.Value.ToString());

            // Log file ID and new size only — never log filename or content.
            _securityLogger.LogFileOperation(
                "FileUpdated",
                fileId: id,
                userId: userId.Value,
                correlationId: CorrelationId,
                sourceIp: SourceIp,
                outcome: "Success",
                fileSizeBytes: file.Length);

            return Ok(ToDto(result));
        }
        catch (InvalidOperationException)
        {
            _securityLogger.LogFileOperation(
                "FileAccessDenied",
                fileId: id,
                userId: userId.Value,
                correlationId: CorrelationId,
                sourceIp: SourceIp,
                outcome: "Denied");

            return NotFound();
        }
    }

    // DELETE: api/v1/Files/{id}
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        var userId = GetCurrentUserId();

        if (userId == null)
            return Unauthorized();

        try
        {
            await _fileService.DeleteAsync(
                id,
                userId.Value,
                userId.Value.ToString());

            _securityLogger.LogFileOperation(
                "FileDeleted",
                fileId: id,
                userId: userId.Value,
                correlationId: CorrelationId,
                sourceIp: SourceIp,
                outcome: "Success");

            return NoContent();
        }
        catch (InvalidOperationException)
        {
            _securityLogger.LogFileOperation(
                "FileAccessDenied",
                fileId: id,
                userId: userId.Value,
                correlationId: CorrelationId,
                sourceIp: SourceIp,
                outcome: "Denied");

            return NotFound();
        }
    }

    // POST: api/v1/Files/{id}/restore
    [HttpPost("{id:guid}/restore")]
    public async Task<IActionResult> Restore(Guid id)
    {
        var userId = GetCurrentUserId();

        if (userId == null)
            return Unauthorized();

        try
        {
            await _fileService.RestoreAsync(
                id,
                userId.Value,
                userId.Value.ToString());

            _securityLogger.LogFileOperation(
                "FileRestored",
                fileId: id,
                userId: userId.Value,
                correlationId: CorrelationId,
                sourceIp: SourceIp,
                outcome: "Success");

            return NoContent();
        }
        catch (InvalidOperationException)
        {
            _securityLogger.LogFileOperation(
                "FileAccessDenied",
                fileId: id,
                userId: userId.Value,
                correlationId: CorrelationId,
                sourceIp: SourceIp,
                outcome: "Denied");

            return NotFound();
        }
    }
}
