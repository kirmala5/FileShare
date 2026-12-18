using FileShare.Api.Data;
using FileShare.Api.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FileShare.Api.Services;

public record CleanupReport(
    int ExpiredLinksRemoved, int FilesDeletedByExpiredLinks, int SoftDeletedPurged,
    int DbRecordsWithoutFile, int FilesWithoutDbRecord, int TempFilesRemoved);

/// <summary>Фоновая очистка: просроченные ссылки, мягко удалённые, «осиротевшие» и временные файлы.</summary>
public class CleanupService : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly StorageOptions _options;
    private readonly ILogger<CleanupService> _log;

    public CleanupService(IServiceScopeFactory scopes, IOptions<StorageOptions> options, ILogger<CleanupService> log)
    {
        _scopes = scopes;
        _options = options.Value;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);   // дать приложению стартовать

            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(Math.Max(1, _options.CleanupIntervalMinutes)));
            do
            {
                try
                {
                    await RunOnceAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _log.LogError(ex, "Ошибка фоновой очистки");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // штатная остановка приложения
        }
    }

    /// <summary>Один проход очистки (вызывается таймером и вручную из админ-панели).</summary>
    public async Task<CleanupReport> RunOnceAsync(CancellationToken ct = default)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<IFileStorageService>();
        var now = DateTime.UtcNow;

        _log.LogInformation("Очистка: старт");

        // 1. Просроченные ссылки (ShareLink.ExpiresAt) и файлы, у которых все ссылки просрочены
        int linksRemoved = 0, filesByLinks = 0;
        var withExpired = await db.Files
            .Include(f => f.ShareLinks)
            .Where(f => !f.IsDeleted && f.ShareLinks.Any(l => l.ExpiresAt != null && l.ExpiresAt < now))
            .ToListAsync(ct);

        foreach (var file in withExpired)
        {
            var expired = file.ShareLinks.Where(l => l.IsExpired(now)).ToList();
            var remaining = file.ShareLinks.Count - expired.Count;
            db.ShareLinks.RemoveRange(expired);
            linksRemoved += expired.Count;

            if (remaining == 0 && _options.DeleteFilesWithExpiredLinks)
            {
                storage.DeletePhysical(file);
                db.Files.Remove(file);
                filesByLinks++;
                _log.LogInformation("Удалён файл {FileId} «{Name}»: срок всех ссылок истёк", file.Id, file.OriginalName);
            }
            else if (remaining == 0)
            {
                file.IsPublic = false;
            }
        }
        await db.SaveChangesAsync(ct);

        // 2. Мягко удалённые файлы старше срока хранения
        var cutoff = now.AddDays(-_options.SoftDeleteRetentionDays);
        var purge = await db.Files.Where(f => f.IsDeleted && f.DeletedAt != null && f.DeletedAt < cutoff).ToListAsync(ct);
        foreach (var f in purge)
        {
            storage.DeletePhysical(f);
            db.Files.Remove(f);
        }
        await db.SaveChangesAsync(ct);

        // 3a. Записи в БД без файла на диске
        int dbWithoutFile = 0;
        var records = await db.Files.Where(f => !f.IsDeleted).ToListAsync(ct);
        foreach (var f in records)
        {
            if (!storage.Exists(f))
            {
                db.Files.Remove(f);
                dbWithoutFile++;
                _log.LogWarning("Запись {FileId} «{Name}» без файла на диске — удалена из БД", f.Id, f.OriginalName);
            }
        }
        await db.SaveChangesAsync(ct);

        // 3b. Файлы на диске без записи в БД (с «льготным» периодом, чтобы не задеть текущие загрузки)
        int diskWithoutDb = 0;
        var known = (await db.Files.Select(f => new { f.OwnerId, f.StoredName }).ToListAsync(ct))
            .Select(x => Path.GetFullPath(storage.ResolvePath(x.OwnerId, x.StoredName)))
            .ToHashSet(StringComparer.Ordinal);
        var grace = now.AddHours(-_options.OrphanGraceHours);

        foreach (var dir in Directory.EnumerateDirectories(storage.RootPath))
        {
            if (Path.GetFileName(dir) == FileStorageService.TempFolderName) continue;
            foreach (var path in Directory.EnumerateFiles(dir))
            {
                if (known.Contains(Path.GetFullPath(path))) continue;
                if (File.GetLastWriteTimeUtc(path) > grace) continue;
                File.Delete(path);
                diskWithoutDb++;
                _log.LogWarning("Файл {Path} без записи в БД — удалён с диска", path);
            }
        }

        // 4. Временные файлы загрузки
        int temp = 0;
        var tempDir = Path.Combine(storage.RootPath, FileStorageService.TempFolderName);
        var tempCutoff = now.AddHours(-_options.TempRetentionHours);
        if (Directory.Exists(tempDir))
        {
            foreach (var path in Directory.EnumerateFiles(tempDir))
            {
                if (File.GetLastWriteTimeUtc(path) > tempCutoff) continue;
                File.Delete(path);
                temp++;
            }
        }

        var report = new CleanupReport(linksRemoved, filesByLinks, purge.Count, dbWithoutFile, diskWithoutDb, temp);
        _log.LogInformation(
            "Очистка завершена: просроченных ссылок {Links}, файлов по истёкшим ссылкам {FilesByLinks}, " +
            "мягко удалённых {Purged}, записей без файла {DbOnly}, файлов без записи {DiskOnly}, временных {Temp}",
            report.ExpiredLinksRemoved, report.FilesDeletedByExpiredLinks, report.SoftDeletedPurged,
            report.DbRecordsWithoutFile, report.FilesWithoutDbRecord, report.TempFilesRemoved);
        return report;
    }
}
