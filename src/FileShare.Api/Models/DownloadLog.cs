namespace FileShare.Api.Models;

/// <summary>Журнал скачиваний: кто, когда, с какого IP.</summary>
public class DownloadLog
{
    public Guid Id { get; set; }
    public Guid FileId { get; set; }
    public FileMetadata File { get; set; } = null!;
    public Guid? ShareLinkId { get; set; }
    public ShareLink? ShareLink { get; set; }
    public Guid? UserId { get; set; }          // null — анонимное скачивание по публичной ссылке
    public User? User { get; set; }
    public string IpAddress { get; set; } = "";
    public string? UserAgent { get; set; }
    public DateTime DownloadedAt { get; set; }
}
