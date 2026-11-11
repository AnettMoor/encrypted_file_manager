using App.Application.DTOs;
using App.Application.Interfaces;
using App.Application.Services;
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
    private readonly ILogger<FilesController> _logger;
    private readonly ISecurityEventLogger _securityLogger;

    public FilesController(
        ILogger<FilesController> logger,
        IFileService fileService,
        ISecurityEventLogger securityLogger)
    {
        _logger = logger;
        _fileService = fileService;
        _securityLogger = securityLogger;
    }

    private Guid? GetCurrentUserId() => User.GetUserId();

    private string SourceIp =>
        HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    private string? CorrelationId =>
        HttpContext.GetCorrelationId();

    // Upload cap (A04: Insecure Design). Files are buffered in memory for encryption,
    // so an explicit limit prevents memory exhaustion. Keep in sync with nginx
    // client_max_body_size and MAX_UPLOAD_BYTES in the frontend.
    private const long MaxUploadBytes = 25 * 1024 * 1024;

    // Multipart overhead allowance on top of the file itself.
    private const long MaxRequestBytes = MaxUploadBytes + 64 * 1024;

    // Runs the file type allowlist and signature check before anything is encrypted or stored.
    // Returns null if the type is allowed. The response does not say which check failed;
    // the reason category goes to the security log only.
    private async Task<ActionResult?> RejectDisallowedFileTypeAsync(
        string fileName,
        Stream content,
        string operation,
        Guid? fileId,
        Guid userId)
    {
        var rejection = await FileTypeValidator.ValidateAsync(fileName, content);

        if (rejection == FileTypeRejection.None)
            return null;

        _securityLogger.LogFileUploadRejected(
            operation,
            fileId: fileId,
            userId: userId,
            correlationId: CorrelationId,
            sourceIp: SourceIp,
            reason: rejection.ToString());

        return BadRequest("File type not allowed.");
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

        if (search != null && search.Length > FileNameValidator.MaxLength)
            return BadRequest($"Search term must be at most {FileNameValidator.MaxLength} characters.");

        IEnumerable<FileResponseDto> files;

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

        return Ok(files);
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

        return Ok(file);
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

        // The stored content type is client-supplied, so it is not echoed back.
        var (decryptedBytes, _, fileName) = result.Value;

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

        // Always serve as opaque binary with Content-Disposition: attachment so the browser
        // saves the file instead of rendering it (e.g. uploaded HTML/SVG cannot run as XSS).
        return File(decryptedBytes, "application/octet-stream", safeFileName);
    }

    // GET: api/v1/Files/deleted
    [HttpGet("deleted")]
    public async Task<ActionResult<IEnumerable<FileResponseDto>>> GetDeleted()
    {
        var userId = GetCurrentUserId();

        if (userId == null)
            return Unauthorized();

        var files = await _fileService.GetAllDeletedAsync(userId.Value);

        return Ok(files);
    }

    // POST: api/v1/Files
    [HttpPost]
    [RequestSizeLimit(MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestBytes)]
    public async Task<ActionResult<FileResponseDto>> Create(
        [FromForm] IFormFile file)
    {
        var userId = GetCurrentUserId();

        if (userId == null)
            return Unauthorized();

        if (file == null || file.Length == 0)
            return BadRequest("File is required.");

        if (file.Length > MaxUploadBytes)
            return StatusCode(StatusCodes.Status413PayloadTooLarge,
                new { message = $"File must be at most {MaxUploadBytes / (1024 * 1024)} MB." });

        var fileName = FileNameValidator.Validate(file.FileName, out var fileNameError);
        if (fileName == null)
            return BadRequest(fileNameError);

        await using var uploadStream = file.OpenReadStream();

        var typeRejected = await RejectDisallowedFileTypeAsync(
            fileName, uploadStream, "FileUploadRejected", fileId: null, userId.Value);
        if (typeRejected != null)
            return typeRejected;

        using var memoryStream = new MemoryStream();

        // The type check rewound the stream, so this copies the whole file.
        await uploadStream.CopyToAsync(memoryStream);

        var fileContent = memoryStream.ToArray();

        var storageKey = Guid.NewGuid().ToString();

        var createdBy = userId.Value.ToString();

        var result = await _fileService.CreateAsync(
            userId.Value,
            fileName,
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
            result);
    }

    // PUT: api/v1/Files/{id}
    [HttpPut("{id:guid}")]
    [RequestSizeLimit(MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestBytes)]
    public async Task<ActionResult<FileResponseDto>> Update(
        Guid id,
        IFormFile file)
    {
        var userId = GetCurrentUserId();

        if (userId == null)
            return Unauthorized();

        if (file == null || file.Length == 0)
            return BadRequest("File is required.");

        if (file.Length > MaxUploadBytes)
            return StatusCode(StatusCodes.Status413PayloadTooLarge,
                new { message = $"File must be at most {MaxUploadBytes / (1024 * 1024)} MB." });

        var fileName = FileNameValidator.Validate(file.FileName, out var fileNameError);
        if (fileName == null)
            return BadRequest(fileNameError);

        await using var uploadStream = file.OpenReadStream();

        var typeRejected = await RejectDisallowedFileTypeAsync(
            fileName, uploadStream, "FileUpdateRejected", fileId: id, userId.Value);
        if (typeRejected != null)
            return typeRejected;

        using var memoryStream = new MemoryStream();

        // The type check rewound the stream, so this copies the whole file.
        await uploadStream.CopyToAsync(memoryStream);

        var fileContent = memoryStream.ToArray();

        try
        {
            var result = await _fileService.UpdateAsync(
                id,
                userId.Value,
                fileName,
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

            return Ok(result);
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

    // DELETE: api/v1/Files/{id}/permanent
    // Secure deletion of a file in the trash: the encrypted bytes are overwritten and removed
    // from disk, and the database row with its nonce and tag is deleted. Cannot be undone.
    [HttpDelete("{id:guid}/permanent")]
    public async Task<IActionResult> Purge(Guid id)
    {
        var userId = GetCurrentUserId();

        if (userId == null)
            return Unauthorized();

        try
        {
            await _fileService.PurgeAsync(id, userId.Value);

            _securityLogger.LogFileOperation(
                "FilePurged",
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

    // DELETE: api/v1/Files/deleted
    // Empties the trash: permanently deletes every soft-deleted file of the current user.
    [HttpDelete("deleted")]
    public async Task<IActionResult> PurgeAllDeleted()
    {
        var userId = GetCurrentUserId();

        if (userId == null)
            return Unauthorized();

        var purgedIds = await _fileService.PurgeAllDeletedAsync(userId.Value);

        foreach (var purgedId in purgedIds)
        {
            _securityLogger.LogFileOperation(
                "FilePurged",
                fileId: purgedId,
                userId: userId.Value,
                correlationId: CorrelationId,
                sourceIp: SourceIp,
                outcome: "Success");
        }

        return NoContent();
    }
}
