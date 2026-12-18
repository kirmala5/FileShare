using FileShare.Api.Data;
using FileShare.Api.Dtos;
using FileShare.Api.Extensions;
using FileShare.Api.Models;
using FileShare.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;
using System.Security.Cryptography;

namespace FileShare.Api.Controllers;

[ApiController]
[Route("api/files")]
[Authorize]
public class FilesController : ControllerBase
{
    private const long RequestLimit = 524_288_000;   // 500 МБ на запрос; лимит одного файла — в FileValidator

    private readonly AppDbContext _db;
    private readonly IFileStorageService _storage;
    private readonly ILogger<FilesController> _log;

    public FilesController(AppDbContext db, IFileStorageService storage, ILogger<FilesController> log)
    {
        _db = db;
        _storage = storage;
        _log = log;
    }

    private static FileDto ToDto(FileMetadata f) =>
        new(f.Id, f.OriginalName, f.Size, f.MimeType, f.Sha256, f.UploadedAt, f.OwnerId, f.IsPublic);

    /// <summary>Файл, доступный текущему пользователю: свой, а для Admin — любой.</summary>
    private async Task<FileMetadata?> FindAccessibleAsync(Guid id, CancellationToken ct, bool withLinks = false)
    {
        var userId = User.GetUserId();
        var query = _db.Files.Where(f => f.Id == id && !f.IsDeleted);
        if (withLinks) query = query.Include(f => f.ShareLinks);
        var file = await query.FirstOrDefaultAsync(ct);
        if (file is null) return null;
        return file.OwnerId == userId || User.IsAdmin() ? file : null;   // чужой файл = 404
    }

    /// <summary>Список файлов: пагинация, сортировка (name|size|date), поиск по имени.</summary>
    [HttpGet]
    public async Task<ActionResult<PagedResult<FileDto>>> List([FromQuery] FileListQuery q, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var page = Math.Max(1, q.Page);
        var pageSize = Math.Clamp(q.PageSize, 1, 100);

        var query = _db.Files.AsNoTracking().Where(f => !f.IsDeleted);
        if (!(q.All && User.IsAdmin()))
            query = query.Where(f => f.OwnerId == userId);

        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var pattern = "%" + q.Search.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            query = query.Where(f => EF.Functions.Like(f.OriginalName, pattern, "\\"));
        }

        var total = await query.CountAsync(ct);

        IQueryable<FileMetadata> ordered = (q.Sort?.ToLowerInvariant(), q.Desc) switch
        {
            ("name", true) => query.OrderByDescending(f => f.OriginalName),
            ("name", false) => query.OrderBy(f => f.OriginalName),
            ("size", true) => query.OrderByDescending(f => f.Size),
            ("size", false) => query.OrderBy(f => f.Size),
            (_, true) => query.OrderByDescending(f => f.UploadedAt),
            _ => query.OrderBy(f => f.UploadedAt),
        };

        var items = await ordered
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(f => new FileDto(f.Id, f.OriginalName, f.Size, f.MimeType, f.Sha256,
                f.UploadedAt, f.OwnerId, f.IsPublic))
            .ToListAsync(ct);

        return new PagedResult<FileDto>(items, total, page, pageSize);
    }

    /// <summary>
    /// Загрузка (multipart/form-data, поле «file»). Один файл → 201 + FileDto,
    /// несколько файлов → 200 + UploadBatchResult.
    /// </summary>
    [HttpPost]
    [EnableRateLimiting("uploads")]
    [RequestSizeLimit(RequestLimit)]
    [RequestFormLimits(MultipartBodyLengthLimit = RequestLimit)]
    [Consumes("multipart/form-data")]
    [ProducesResponseType(typeof(FileDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(UploadBatchResult), StatusCodes.Status200OK)]
    public async Task<IActionResult> Upload([FromForm(Name = "file")] List<IFormFile> files, CancellationToken ct)
    {
        if (files is null || files.Count == 0)
            return Problem(detail: "Не передан файл (поле «file»).", statusCode: 400);

        var userId = User.GetUserId();
        var ip = HttpContext.GetIp();
        var uploaded = new List<FileDto>();
        var failed = new List<UploadError>();

        foreach (var file in files)
        {
            try
            {
                var meta = await _storage.SaveAsync(userId, file, ct);
                uploaded.Add(ToDto(meta));
                _log.LogInformation("Загрузка: пользователь {UserId} файл {FileId} «{Name}» {Size} байт, IP {Ip}",
                    userId, meta.Id, meta.OriginalName, meta.Size, ip);
            }
            catch (FileValidationException ex)
            {
                _log.LogWarning("Отклонена загрузка «{Name}» пользователем {UserId}, IP {Ip}: {Reason}",
                    file.FileName, userId, ip, ex.Message);
                if (files.Count == 1) return Problem(detail: ex.Message, statusCode: ex.StatusCode);
                failed.Add(new UploadError(file.FileName, ex.Message));
            }
        }

        if (files.Count == 1)
            return CreatedAtAction(nameof(Get), new { id = uploaded[0].Id }, uploaded[0]);
        return Ok(new UploadBatchResult(uploaded, failed));
    }

    /// <summary>Метаданные файла и его публичные ссылки.</summary>
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<FileDetailsDto>> Get(Guid id, CancellationToken ct)
    {
        var f = await FindAccessibleAsync(id, ct, withLinks: true);
        if (f is null) return NotFound();

        var now = DateTime.UtcNow;
        var links = f.ShareLinks.OrderByDescending(l => l.CreatedAt)
            .Select(l => new ShareLinkDto(l.Id, l.Token, l.ExpiresAt, l.MaxDownloads,
                l.DownloadCount, l.CreatedAt, l.IsActive(now)))
            .ToList();

        return new FileDetailsDto(f.Id, f.OriginalName, f.Size, f.MimeType, f.Sha256,
            f.UploadedAt, f.OwnerId, f.IsPublic, links);
    }

    /// <summary>Скачивание владельцем (поддерживает HTTP Range — частичное скачивание/докачка).</summary>
    [HttpGet("{id:guid}/download")]
    [EnableRateLimiting("downloads")]
    public async Task<IActionResult> Download(Guid id, CancellationToken ct)
    {
        var file = await FindAccessibleAsync(id, ct);
        if (file is null) return NotFound();

        if (!_storage.Exists(file))
        {
            _log.LogError("Файл {FileId} есть в БД, но отсутствует на диске", file.Id);
            return Problem(detail: "Файл отсутствует в хранилище.", statusCode: 404);
        }

        if (Request.CountsAsNewDownload())
        {
            var userId = User.GetUserId();
            _db.DownloadLogs.Add(new DownloadLog
            {
                Id = Guid.NewGuid(),
                FileId = file.Id,
                UserId = userId,
                IpAddress = HttpContext.GetIp(),
                UserAgent = Request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? ua[..Math.Min(ua.Length, 300)] : null,
                DownloadedAt = DateTime.UtcNow,
            });
            await _db.SaveChangesAsync(ct);
            _log.LogInformation("Скачивание: пользователь {UserId} файл {FileId} «{Name}», IP {Ip}",
                userId, file.Id, file.OriginalName, HttpContext.GetIp());
        }

        return File(
            _storage.OpenRead(file),
            file.MimeType,
            file.OriginalName,
            new DateTimeOffset(file.UploadedAt, TimeSpan.Zero),
            new EntityTagHeaderValue($"\"{file.Sha256}\""),
            enableRangeProcessing: true);
    }

    /// <summary>Мягкое удаление (по умолчанию) или физическое (?permanent=true).</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, [FromQuery] bool permanent, CancellationToken ct)
    {
        var file = await FindAccessibleAsync(id, ct, withLinks: true);
        if (file is null) return NotFound();

        if (permanent)
        {
            _storage.DeletePhysical(file);
            _db.Files.Remove(file);
        }
        else
        {
            file.IsDeleted = true;
            file.DeletedAt = DateTime.UtcNow;
            file.IsPublic = false;
            _db.ShareLinks.RemoveRange(file.ShareLinks);
        }
        await _db.SaveChangesAsync(ct);

        _log.LogInformation("Удаление ({Mode}): пользователь {UserId} файл {FileId} «{Name}», IP {Ip}",
            permanent ? "физическое" : "мягкое", User.GetUserId(), file.Id, file.OriginalName, HttpContext.GetIp());
        return NoContent();
    }

    /// <summary>Переименование (расширение менять нельзя — белый список).</summary>
    [HttpPatch("{id:guid}")]
    public async Task<ActionResult<FileDto>> Rename(Guid id, [FromBody] RenameRequest request, CancellationToken ct)
    {
        var file = await FindAccessibleAsync(id, ct);
        if (file is null) return NotFound();

        string safe;
        try { safe = FileValidator.SanitizeName(request.Name); }
        catch (FileValidationException ex) { return Problem(detail: ex.Message, statusCode: ex.StatusCode); }

        var storedExt = Path.GetExtension(file.StoredName);
        var newExt = Path.GetExtension(safe);
        if (newExt.Length == 0) safe += storedExt;
        else if (!string.Equals(newExt, storedExt, StringComparison.OrdinalIgnoreCase))
            return Problem(detail: $"Расширение файла менять нельзя (должно быть {storedExt}).", statusCode: 400);

        var old = file.OriginalName;
        file.OriginalName = safe;
        await _db.SaveChangesAsync(ct);

        _log.LogInformation("Переименование: пользователь {UserId} файл {FileId} «{Old}» → «{New}», IP {Ip}",
            User.GetUserId(), file.Id, old, safe, HttpContext.GetIp());
        return ToDto(file);
    }

    /// <summary>Создать публичную ссылку (токен, срок действия и/или лимит скачиваний).</summary>
    [HttpPost("{id:guid}/share")]
    [ProducesResponseType(typeof(ShareLinkDto), StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateShare(Guid id, [FromBody] CreateShareRequest? request, CancellationToken ct)
    {
        var file = await FindAccessibleAsync(id, ct);
        if (file is null) return NotFound();

        var now = DateTime.UtcNow;
        var link = new ShareLink
        {
            Id = Guid.NewGuid(),
            FileId = file.Id,
            Token = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(24)),
            CreatedAt = now,
            ExpiresAt = request?.ExpiresInMinutes is { } m ? now.AddMinutes(m) : null,
            MaxDownloads = request?.MaxDownloads,
        };
        file.IsPublic = true;
        _db.ShareLinks.Add(link);
        await _db.SaveChangesAsync(ct);

        _log.LogInformation("Публичная ссылка: пользователь {UserId} файл {FileId}, срок до {Expires}, лимит {Max}, IP {Ip}",
            User.GetUserId(), file.Id, link.ExpiresAt, link.MaxDownloads, HttpContext.GetIp());

        var dto = new ShareLinkDto(link.Id, link.Token, link.ExpiresAt, link.MaxDownloads, 0, link.CreatedAt, true);
        return StatusCode(StatusCodes.Status201Created, dto);
    }

    /// <summary>Отозвать все публичные ссылки файла (файл снова приватный).</summary>
    [HttpDelete("{id:guid}/share")]
    public async Task<IActionResult> RevokeShares(Guid id, CancellationToken ct)
    {
        var file = await FindAccessibleAsync(id, ct, withLinks: true);
        if (file is null) return NotFound();

        _db.ShareLinks.RemoveRange(file.ShareLinks);
        file.IsPublic = false;
        await _db.SaveChangesAsync(ct);

        _log.LogInformation("Ссылки отозваны: пользователь {UserId} файл {FileId}, IP {Ip}",
            User.GetUserId(), file.Id, HttpContext.GetIp());
        return NoContent();
    }

    /// <summary>Журнал скачиваний файла: кто, когда, IP.</summary>
    [HttpGet("{id:guid}/downloads")]
    public async Task<ActionResult<List<DownloadLogDto>>> Downloads(Guid id, CancellationToken ct)
    {
        var file = await FindAccessibleAsync(id, ct);
        if (file is null) return NotFound();

        return await _db.DownloadLogs.AsNoTracking()
            .Where(l => l.FileId == id)
            .OrderByDescending(l => l.DownloadedAt)
            .Take(200)
            .Select(l => new DownloadLogDto(l.DownloadedAt, l.User != null ? l.User.Username : null,
                l.IpAddress, l.ShareLinkId != null))
            .ToListAsync(ct);
    }
}
