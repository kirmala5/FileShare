namespace FileShare.Api.Models;

public class ShareLink
{
    public Guid Id { get; set; }
    public string Token { get; set; } = "";
    public Guid FileId { get; set; }
    public FileMetadata File { get; set; } = null!;
    public DateTime? ExpiresAt { get; set; }
    public int? MaxDownloads { get; set; }
    public int DownloadCount { get; set; }
    public DateTime CreatedAt { get; set; }

    public bool IsExpired(DateTime nowUtc) => ExpiresAt is { } e && e <= nowUtc;

    public bool IsExhausted => MaxDownloads is { } m && DownloadCount >= m;

    public bool IsActive(DateTime nowUtc) => !IsExpired(nowUtc) && !IsExhausted;
}
