using System.ComponentModel.DataAnnotations;

namespace FileShare.Api.Dtos;

// ---------- Auth ----------
public class RegisterRequest
{
    [Required, StringLength(32, MinimumLength = 3)]
    public string Username { get; set; } = "";

    [Required, StringLength(128, MinimumLength = 8)]
    public string Password { get; set; } = "";
}

public class LoginRequest
{
    [Required] public string Username { get; set; } = "";
    [Required] public string Password { get; set; } = "";
}

public record LoginResponse(string Token, DateTime ExpiresAt, string Username, string Role);
public record UserDto(Guid Id, string Username, string Role, DateTime CreatedAt);

// ---------- Files ----------
public record FileDto(
    Guid Id, string Name, long Size, string MimeType, string Sha256,
    DateTime UploadedAt, Guid OwnerId, bool IsPublic);

public record ShareLinkDto(
    Guid Id, string Token, DateTime? ExpiresAt, int? MaxDownloads,
    int DownloadCount, DateTime CreatedAt, bool IsActive);

public record FileDetailsDto(
    Guid Id, string Name, long Size, string MimeType, string Sha256,
    DateTime UploadedAt, Guid OwnerId, bool IsPublic, List<ShareLinkDto> ShareLinks);

public record PagedResult<T>(List<T> Items, int Total, int Page, int PageSize);

public record UploadError(string Name, string Error);
public record UploadBatchResult(List<FileDto> Uploaded, List<UploadError> Failed);

public class FileListQuery
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
    /// <summary>name | size | date</summary>
    public string Sort { get; set; } = "date";
    public bool Desc { get; set; } = true;
    public string? Search { get; set; }
    /// <summary>Только для Admin: показать файлы всех пользователей.</summary>
    public bool All { get; set; }
}

public class RenameRequest
{
    [Required, StringLength(200, MinimumLength = 1)]
    public string Name { get; set; } = "";
}

public class CreateShareRequest
{
    [Range(1, 525600)] public int? ExpiresInMinutes { get; set; }
    [Range(1, 1000000)] public int? MaxDownloads { get; set; }
}

public record DownloadLogDto(DateTime DownloadedAt, string? Username, string IpAddress, bool ViaShareLink);

public record PublicShareInfo(
    string Name, long Size, string MimeType, DateTime? ExpiresAt, int? RemainingDownloads);

// ---------- Admin ----------
public record AdminUserDto(
    Guid Id, string Username, string Role, bool IsBlocked,
    DateTime CreatedAt, int FilesCount, long TotalSize);

public record AdminStatsDto(
    int Users, int BlockedUsers, int Files, long TotalSize,
    int ActiveShareLinks, int TotalDownloads, int DownloadsLast24h);
