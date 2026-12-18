namespace FileShare.Api.Settings;

public class StorageOptions
{
    public const string Section = "Storage";

    /// <summary>Корневая папка хранилища (относительный путь считается от ContentRoot).</summary>
    public string RootPath { get; set; } = "uploads";
    public long MaxFileSizeBytes { get; set; } = 100L * 1024 * 1024;
    public long MaxRequestBytes { get; set; } = 500L * 1024 * 1024;
    public string[] AllowedExtensions { get; set; } =
        new[] { ".pdf", ".docx", ".xlsx", ".pptx", ".png", ".jpg", ".jpeg", ".gif", ".zip", ".txt" };
    public int TempRetentionHours { get; set; } = 1;
    public int SoftDeleteRetentionDays { get; set; } = 7;
    public int OrphanGraceHours { get; set; } = 1;
    public int CleanupIntervalMinutes { get; set; } = 60;
    public bool DeleteFilesWithExpiredLinks { get; set; } = true;
}

public class JwtOptions
{
    public const string Section = "Jwt";

    public string Issuer { get; set; } = "FileShare";
    public string Audience { get; set; } = "FileShare.Clients";
    public string Key { get; set; } = "";
    public int ExpiresMinutes { get; set; } = 60;
}

public class SeedAdminOptions
{
    public const string Section = "SeedAdmin";

    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
}
