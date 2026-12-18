using System.Security.Cryptography;
using FileShare.Api.Models;
using FileShare.Api.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace FileShare.Tests;

public sealed class FileStorageServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "fileshare-tests-" + Guid.NewGuid().ToString("N"));
    private readonly TestDb _testDb = new();

    private FileStorageService CreateService(long maxSize = 1024 * 1024)
    {
        var options = TestHelpers.Storage(_root, maxSize);
        return new FileStorageService(_testDb.Db, new FileValidator(options), options,
            NullLogger<FileStorageService>.Instance);
    }

    private async Task<Guid> CreateUserAsync()
    {
        var user = new User { Id = Guid.NewGuid(), Username = "u" + Guid.NewGuid().ToString("N")[..8], PasswordHash = "x", CreatedAt = DateTime.UtcNow };
        _testDb.Db.Users.Add(user);
        await _testDb.Db.SaveChangesAsync();
        return user.Id;
    }

    [Fact]
    public async Task Save_StoresFileUnderUserFolder_WithGuidName_AndCorrectHash()
    {
        var service = CreateService();
        var userId = await CreateUserAsync();

        var meta = await service.SaveAsync(userId, TestHelpers.FormFile(TestHelpers.PdfBytes, "My Report.pdf", "application/pdf"));

        Assert.Equal("My Report.pdf", meta.OriginalName);
        Assert.EndsWith(".pdf", meta.StoredName);
        Assert.DoesNotContain("Report", meta.StoredName);
        Assert.True(Guid.TryParseExact(Path.GetFileNameWithoutExtension(meta.StoredName), "N", out _));

        var path = service.ResolvePath(userId, meta.StoredName);
        Assert.True(File.Exists(path));
        Assert.Equal(Path.Combine(_root, userId.ToString("D")), Path.GetDirectoryName(path));
        Assert.Equal(TestHelpers.PdfBytes.Length, meta.Size);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(TestHelpers.PdfBytes)).ToLowerInvariant(), meta.Sha256);
        Assert.Equal("application/pdf", meta.MimeType);
        Assert.Single(_testDb.Db.Files);
    }

    [Fact]
    public async Task Save_PathTraversalInFileName_StaysInsideUserFolder()
    {
        var service = CreateService();
        var userId = await CreateUserAsync();

        var meta = await service.SaveAsync(userId, TestHelpers.FormFile(TestHelpers.PdfBytes, "../../evil.pdf", "application/pdf"));

        Assert.Equal("evil.pdf", meta.OriginalName);
        var path = service.ResolvePath(userId, meta.StoredName);
        Assert.StartsWith(Path.Combine(_root, userId.ToString("D")), path);
    }

    [Fact]
    public async Task Save_SameNameTwice_DoesNotOverwrite()
    {
        var service = CreateService();
        var userId = await CreateUserAsync();

        var a = await service.SaveAsync(userId, TestHelpers.FormFile(TestHelpers.PdfBytes, "a.pdf", "application/pdf"));
        var b = await service.SaveAsync(userId, TestHelpers.FormFile(TestHelpers.PdfBytes, "a.pdf", "application/pdf"));

        Assert.NotEqual(a.StoredName, b.StoredName);
        Assert.True(service.Exists(a));
        Assert.True(service.Exists(b));
    }

    [Fact]
    public async Task Save_WrongMagicBytes_IsRejected_AndLeavesNoFiles()
    {
        var service = CreateService();
        var userId = await CreateUserAsync();

        await Assert.ThrowsAsync<FileValidationException>(() =>
            service.SaveAsync(userId, TestHelpers.FormFile(TestHelpers.PdfBytes, "fake.png", "image/png")));

        Assert.Empty(_testDb.Db.Files);
        Assert.Empty(Directory.GetFiles(Path.Combine(_root, "tmp")));
    }

    [Fact]
    public async Task Save_TooLarge_IsRejected()
    {
        var service = CreateService(maxSize: 10);
        var userId = await CreateUserAsync();

        var ex = await Assert.ThrowsAsync<FileValidationException>(() =>
            service.SaveAsync(userId, TestHelpers.FormFile(TestHelpers.PdfBytes, "big.pdf", "application/pdf")));
        Assert.Equal(413, ex.StatusCode);
    }

    [Fact]
    public void ResolvePath_RejectsTraversal()
    {
        var service = CreateService();
        Assert.Throws<InvalidOperationException>(() => service.ResolvePath(Guid.NewGuid(), "../../../etc/passwd"));
    }

    [Fact]
    public async Task DeletePhysical_RemovesFile()
    {
        var service = CreateService();
        var userId = await CreateUserAsync();
        var meta = await service.SaveAsync(userId, TestHelpers.FormFile(TestHelpers.PngBytes, "i.png", "image/png"));

        service.DeletePhysical(meta);

        Assert.False(service.Exists(meta));
    }

    public void Dispose()
    {
        _testDb.Dispose();
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }
}
