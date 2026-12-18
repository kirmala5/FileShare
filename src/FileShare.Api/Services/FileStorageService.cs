using System.Security.Cryptography;
using FileShare.Api.Data;
using FileShare.Api.Models;
using FileShare.Api.Settings;
using Microsoft.Extensions.Options;

namespace FileShare.Api.Services;

public class FileStorageService : IFileStorageService
{
    public const string TempFolderName = "tmp";

    private readonly AppDbContext _db;
    private readonly FileValidator _validator;
    private readonly StorageOptions _options;
    private readonly ILogger<FileStorageService> _log;

    public string RootPath { get; }

    public FileStorageService(AppDbContext db, FileValidator validator,
        IOptions<StorageOptions> options, ILogger<FileStorageService> log)
    {
        _db = db;
        _validator = validator;
        _options = options.Value;
        _log = log;
        RootPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_options.RootPath));
        Directory.CreateDirectory(Path.Combine(RootPath, TempFolderName));
    }

    public async Task<FileMetadata> SaveAsync(Guid ownerId, IFormFile file, CancellationToken ct = default)
    {
        // 1. Имя, размер, расширение, MIME
        var validated = _validator.ValidateMetadata(file.FileName, file.ContentType, file.Length);

        // 2. Потоковая запись во временный файл с подсчётом SHA-256 и контролем размера
        var tempPath = Path.Combine(RootPath, TempFolderName, Guid.NewGuid().ToString("N") + ".part");
        string sha256;
        long total = 0;

        try
        {
            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var src = file.OpenReadStream())
            await using (var dst = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write,
                             System.IO.FileShare.None, 81920, useAsync: true))
            {
                var head = new byte[512];
                var headLen = await src.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false, ct);

                // 3. Магические байты
                _validator.ValidateSignature(validated.Extension, head.AsSpan(0, headLen));

                hasher.AppendData(head, 0, headLen);
                await dst.WriteAsync(head.AsMemory(0, headLen), ct);
                total = headLen;

                var buffer = new byte[81920];
                int read;
                while ((read = await src.ReadAsync(buffer, ct)) > 0)
                {
                    total += read;
                    if (total > _options.MaxFileSizeBytes)
                        throw new FileValidationException("Файл слишком большой.", 413);
                    hasher.AppendData(buffer, 0, read);
                    await dst.WriteAsync(buffer.AsMemory(0, read), ct);
                }
            }
            sha256 = Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant();
        }
        catch
        {
            TryDelete(tempPath);
            throw;
        }

        // 4. Итоговое имя на диске = GUID + расширение. Оригинальное имя хранится только в БД.
        var storedName = Guid.NewGuid().ToString("N") + validated.Extension;
        var finalPath = ResolvePath(ownerId, storedName);
        Directory.CreateDirectory(Path.GetDirectoryName(finalPath)!);
        File.Move(tempPath, finalPath);

        var meta = new FileMetadata
        {
            Id = Guid.NewGuid(),
            OriginalName = validated.SafeName,
            StoredName = storedName,
            Size = total,
            MimeType = validated.MimeType,
            Sha256 = sha256,
            UploadedAt = DateTime.UtcNow,
            OwnerId = ownerId,
        };

        try
        {
            _db.Files.Add(meta);
            await _db.SaveChangesAsync(ct);
        }
        catch
        {
            TryDelete(finalPath);   // не оставляем «осиротевший» файл, если БД недоступна
            throw;
        }

        return meta;
    }

    public string ResolvePath(Guid ownerId, string storedName)
    {
        var full = Path.GetFullPath(Path.Combine(RootPath, ownerId.ToString("D"), storedName));
        var expectedDir = Path.Combine(RootPath, ownerId.ToString("D")) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(expectedDir, StringComparison.Ordinal))
            throw new InvalidOperationException("Попытка выхода за пределы каталога хранилища (path traversal).");
        return full;
    }

    public bool Exists(FileMetadata file) => File.Exists(ResolvePath(file.OwnerId, file.StoredName));

    public Stream OpenRead(FileMetadata file) =>
        new FileStream(ResolvePath(file.OwnerId, file.StoredName), FileMode.Open, FileAccess.Read,
            System.IO.FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);

    public void DeletePhysical(FileMetadata file)
    {
        var path = ResolvePath(file.OwnerId, file.StoredName);
        if (File.Exists(path))
        {
            File.Delete(path);
            _log.LogInformation("Физически удалён файл {FileId} ({StoredName})", file.Id, file.StoredName);
        }
    }

    private void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) { _log.LogWarning(ex, "Не удалось удалить временный файл {Path}", path); }
    }
}
