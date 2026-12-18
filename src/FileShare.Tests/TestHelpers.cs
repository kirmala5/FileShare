using FileShare.Api.Data;
using FileShare.Api.Settings;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FileShare.Tests;

public sealed class TestDb : IDisposable
{
    private readonly SqliteConnection _connection;
    public AppDbContext Db { get; }

    public TestDb()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options;
        Db = new AppDbContext(options);
        Db.Database.EnsureCreated();
    }

    public void Dispose()
    {
        Db.Dispose();
        _connection.Dispose();
    }
}

public static class TestHelpers
{
    public static IOptions<StorageOptions> Storage(string root, long maxSize = 1024 * 1024) =>
        Options.Create(new StorageOptions
        {
            RootPath = root,
            MaxFileSizeBytes = maxSize,
            AllowedExtensions = new[] { ".pdf", ".png", ".jpg", ".zip", ".txt" },
        });

    public static IFormFile FormFile(byte[] content, string fileName, string contentType = "application/octet-stream") =>
        new FormFile(new MemoryStream(content), 0, content.Length, "file", fileName)
        {
            Headers = new HeaderDictionary(),
            ContentType = contentType,
        };

    public static readonly byte[] PdfBytes = "%PDF-1.7\nhello pdf content"u8.ToArray();
    public static readonly byte[] PngBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4 };
}
