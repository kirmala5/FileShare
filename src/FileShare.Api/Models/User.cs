namespace FileShare.Api.Models;

public class User
{
    public Guid Id { get; set; }
    public string Username { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string Role { get; set; } = "User";
    public bool IsBlocked { get; set; }
    public DateTime CreatedAt { get; set; }
    public List<FileMetadata> Files { get; set; } = new();
}
