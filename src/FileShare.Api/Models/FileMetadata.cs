namespace FileShare.Api.Models;

public class FileMetadata
{
    public Guid Id { get; set; }
    public string OriginalName { get; set; } = "";
    public string StoredName { get; set; } = "";   // GUID + расширение
    public long Size { get; set; }
    public string MimeType { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public DateTime UploadedAt { get; set; }
    public Guid OwnerId { get; set; }
    public User Owner { get; set; } = null!;
    public bool IsPublic { get; set; }

    /// <summary>Мягкое удаление: файл скрыт, физически удаляется фоновой задачей.</summary>
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }

    public List<ShareLink> ShareLinks { get; set; } = new();
}
