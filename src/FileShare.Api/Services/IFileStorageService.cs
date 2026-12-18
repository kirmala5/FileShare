using FileShare.Api.Models;

namespace FileShare.Api.Services;

public interface IFileStorageService
{
    string RootPath { get; }

    /// <summary>Валидирует, сохраняет файл на диск (uploads/{userId}/{guid}.ext) и пишет метаданные в БД.</summary>
    Task<FileMetadata> SaveAsync(Guid ownerId, IFormFile file, CancellationToken ct = default);

    bool Exists(FileMetadata file);
    Stream OpenRead(FileMetadata file);
    void DeletePhysical(FileMetadata file);
    string ResolvePath(Guid ownerId, string storedName);
}
