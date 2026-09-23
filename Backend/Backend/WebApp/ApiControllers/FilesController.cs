using System.Security.Claims;
using App.Application.Interfaces;
using App.Domain.Entities;
using Microsoft.AspNetCore.Mvc;

[ApiController]
[Route("api/[controller]")]
public class FilesController : ControllerBase
{
    private readonly IFileService _fileService;
    private readonly ILogger<FilesController> _logger;

    public FilesController(
        ILogger<FilesController> logger,
        IFileService fileService)
    {
        _logger = logger;
        _fileService = fileService;
    }

    private Guid? GetCurrentUserId()
    {
        var value = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        return value != null && Guid.TryParse(value, out var id)
            ? id
            : null;
    }

    // GET: api/Files
    // GET: api/Files?search=example
    [HttpGet]
    public async Task<ActionResult<IEnumerable<FileEntity>>> GetFiles(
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

        return Ok(files);
    }

    // GET: api/Files/{id}
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<FileEntity>> Get(Guid id)
    {
        var userId = GetCurrentUserId();

        if (userId == null)
            return Unauthorized();

        var file = await _fileService.GetByIdAsync(id);

        if (file == null)
            return NotFound();

        return Ok(file);
    }

    // GET: api/Files/deleted
    [HttpGet("deleted")]
    public async Task<ActionResult<IEnumerable<FileEntity>>> GetDeleted()
    {
        var userId = GetCurrentUserId();

        if (userId == null)
            return Unauthorized();

        var files = await _fileService.GetAllDeletedAsync(userId.Value);

        return Ok(files);
    }

    // POST: api/Files
    [HttpPost]
    public async Task<ActionResult<FileEntity>> Create(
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

        var storageKey = Guid.NewGuid().ToString();

        var createdBy = userId.Value.ToString();

        var result = await _fileService.CreateAsync(
            userId.Value,
            file.FileName,
            fileContent,
            file.ContentType,
            storageKey,
            createdBy);

        return CreatedAtAction(
            nameof(Get),
            new { id = result.Id },
            result);
    }

    // PUT: api/Files/{id}
    [HttpPut("{id:guid}")]
    public async Task<ActionResult<FileEntity>> Update(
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
                file.FileName,
                fileContent,
                file.ContentType,
                userId.Value.ToString());

            return Ok(result);
        }
        catch (InvalidOperationException)
        {
            return NotFound();
        }
    }

    // DELETE: api/Files/{id}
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
                userId.Value.ToString());

            return NoContent();
        }
        catch (InvalidOperationException)
        {
            return NotFound();
        }
    }

    // POST: api/Files/{id}/restore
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
                userId.Value.ToString());

            return NoContent();
        }
        catch (InvalidOperationException)
        {
            return NotFound();
        }
    }
}