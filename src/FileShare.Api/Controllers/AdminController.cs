using FileShare.Api.Data;
using FileShare.Api.Dtos;
using FileShare.Api.Extensions;
using FileShare.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FileShare.Api.Controllers;

[ApiController]
[Route("api/admin")]
[Authorize(Roles = "Admin")]
public class AdminController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly CleanupService _cleanup;
    private readonly ILogger<AdminController> _log;

    public AdminController(AppDbContext db, CleanupService cleanup, ILogger<AdminController> log)
    {
        _db = db;
        _cleanup = cleanup;
        _log = log;
    }

    /// <summary>Список пользователей с количеством файлов и занятым местом.</summary>
    [HttpGet("users")]
    public async Task<List<AdminUserDto>> Users(CancellationToken ct) =>
        await _db.Users.AsNoTracking()
            .OrderBy(u => u.CreatedAt)
            .Select(u => new AdminUserDto(
                u.Id, u.Username, u.Role, u.IsBlocked, u.CreatedAt,
                u.Files.Count(f => !f.IsDeleted),
                u.Files.Where(f => !f.IsDeleted).Sum(f => (long?)f.Size) ?? 0))
            .ToListAsync(ct);

    /// <summary>Общая статистика сервиса.</summary>
    [HttpGet("stats")]
    public async Task<AdminStatsDto> Stats(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var day = now.AddHours(-24);
        return new AdminStatsDto(
            Users: await _db.Users.CountAsync(ct),
            BlockedUsers: await _db.Users.CountAsync(u => u.IsBlocked, ct),
            Files: await _db.Files.CountAsync(f => !f.IsDeleted, ct),
            TotalSize: await _db.Files.Where(f => !f.IsDeleted).SumAsync(f => (long?)f.Size, ct) ?? 0,
            ActiveShareLinks: await _db.ShareLinks.CountAsync(l =>
                (l.ExpiresAt == null || l.ExpiresAt > now) && (l.MaxDownloads == null || l.DownloadCount < l.MaxDownloads), ct),
            TotalDownloads: await _db.DownloadLogs.CountAsync(ct),
            DownloadsLast24h: await _db.DownloadLogs.CountAsync(l => l.DownloadedAt > day, ct));
    }

    [HttpPost("users/{id:guid}/block")]
    public Task<IActionResult> Block(Guid id, CancellationToken ct) => SetBlocked(id, true, ct);

    [HttpPost("users/{id:guid}/unblock")]
    public Task<IActionResult> Unblock(Guid id, CancellationToken ct) => SetBlocked(id, false, ct);

    private async Task<IActionResult> SetBlocked(Guid id, bool blocked, CancellationToken ct)
    {
        if (id == User.GetUserId())
            return Problem(detail: "Нельзя заблокировать самого себя.", statusCode: 400);

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user is null) return NotFound();

        user.IsBlocked = blocked;
        await _db.SaveChangesAsync(ct);
        _log.LogWarning("Администратор {AdminId} {Action} пользователя {Username} ({UserId}), IP {Ip}",
            User.GetUserId(), blocked ? "заблокировал" : "разблокировал", user.Username, user.Id, HttpContext.GetIp());
        return NoContent();
    }

    /// <summary>Запустить очистку немедленно (то же, что делает фоновая задача раз в час).</summary>
    [HttpPost("cleanup")]
    public async Task<CleanupReport> RunCleanup(CancellationToken ct) => await _cleanup.RunOnceAsync(ct);
}
