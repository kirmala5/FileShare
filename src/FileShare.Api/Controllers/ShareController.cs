using FileShare.Api.Data;
using FileShare.Api.Dtos;
using FileShare.Api.Extensions;
using FileShare.Api.Models;
using FileShare.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;

namespace FileShare.Api.Controllers;

/// <summary>Публичный доступ к файлу по токену — без авторизации.</summary>
[ApiController]
[Route("api/share")]
[AllowAnonymous]
public class ShareController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly IFileStorageService _storage;
    private readonly ILogger<ShareController> _log;

    public ShareController(AppDbContext db, IFileStorageService storage, ILogger<ShareController> log)
    {
        _db = db;
        _storage = storage;
        _log = log;
    }

    /// <summary>Информация о файле для публичной страницы /share/{token}.</summary>
    [HttpGet("{token}/info")]
    public async Task<ActionResult<PublicShareInfo>> Info(string token, CancellationToken ct)
    {
        var link = await _db.ShareLinks.AsNoTracking().Include(l => l.File)
            .FirstOrDefaultAsync(l => l.Token == token, ct);
        if (link is null || link.File.IsDeleted) return NotFound();
        if (!link.IsActive(DateTime.UtcNow))
            return Problem(detail: "Срок действия ссылки истёк или лимит скачиваний исчерпан.", statusCode: 410);

        int? remaining = link.MaxDownloads is { } m ? Math.Max(0, m - link.DownloadCount) : null;
        return new PublicShareInfo(link.File.OriginalName, link.File.Size, link.File.MimeType, link.ExpiresAt, remaining);
    }

    /// <summary>Скачать файл по публичной ссылке (поддерживает Range).</summary>
    [HttpGet("{token}")]
    [EnableRateLimiting("downloads")]
    public async Task<IActionResult> Download(string token, CancellationToken ct)
    {
        var link = await _db.ShareLinks.Include(l => l.File)
            .FirstOrDefaultAsync(l => l.Token == token, ct);
        if (link is null || link.File.IsDeleted) return NotFound();

        var now = DateTime.UtcNow;
        if (!link.IsActive(now))
            return Problem(detail: "Срок действия ссылки истёк или лимит скачиваний исчерпан.", statusCode: 410);

        var file = link.File;
        if (!_storage.Exists(file))
            return Problem(detail: "Файл отсутствует в хранилище.", statusCode: 404);

        if (Request.CountsAsNewDownload())
        {
            // Атомарное увеличение счётчика с проверкой лимита — защита от гонок при параллельных запросах
            var linkId = link.Id;
            var updated = await _db.ShareLinks
                .Where(l => l.Id == linkId && (l.MaxDownloads == null || l.DownloadCount < l.MaxDownloads))
                .ExecuteUpdateAsync(s => s.SetProperty(l => l.DownloadCount, l => l.DownloadCount + 1), ct);
            if (updated == 0)
                return Problem(detail: "Лимит скачиваний исчерпан.", statusCode: 410);

            Guid? userId = User.TryGetUserId(out var uid) ? uid : null;
            var ip = HttpContext.GetIp();
            _db.DownloadLogs.Add(new DownloadLog
            {
                Id = Guid.NewGuid(),
                FileId = file.Id,
                ShareLinkId = link.Id,
                UserId = userId,
                IpAddress = ip,
                UserAgent = Request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? ua[..Math.Min(ua.Length, 300)] : null,
                DownloadedAt = now,
            });
            await _db.SaveChangesAsync(ct);
            _log.LogInformation("Публичное скачивание: файл {FileId} «{Name}», ссылка {LinkId}, пользователь {UserId}, IP {Ip}",
                file.Id, file.OriginalName, link.Id, userId?.ToString() ?? "аноним", ip);
        }

        return File(
            _storage.OpenRead(file),
            file.MimeType,
            file.OriginalName,
            new DateTimeOffset(file.UploadedAt, TimeSpan.Zero),
            new EntityTagHeaderValue($"\"{file.Sha256}\""),
            enableRangeProcessing: true);
    }
}
