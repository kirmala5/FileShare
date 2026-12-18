using FileShare.Api.Models;
using FileShare.Api.Services;
using FileShare.Api.Settings;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace FileShare.Tests;

public sealed class AuthServiceTests : IDisposable
{
    private readonly TestDb _testDb = new();

    private AuthService Create() => new(
        _testDb.Db,
        new PasswordHasher<User>(),
        Options.Create(new JwtOptions { Key = new string('k', 40), ExpiresMinutes = 60 }),
        NullLogger<AuthService>.Instance);

    [Fact]
    public async Task Register_StoresHashedPassword_NotPlainText()
    {
        var user = await Create().RegisterAsync("Alice", "Secret123!");

        Assert.Equal("alice", user.Username);
        Assert.Equal("User", user.Role);
        Assert.NotEqual("Secret123!", user.PasswordHash);
        Assert.DoesNotContain("Secret123!", user.PasswordHash);
    }

    [Fact]
    public async Task Register_DuplicateUsername_Fails_CaseInsensitive()
    {
        var auth = Create();
        await auth.RegisterAsync("bob", "Secret123!");

        var ex = await Assert.ThrowsAsync<AuthException>(() => auth.RegisterAsync("BOB", "Another123!"));
        Assert.Equal(409, ex.StatusCode);
    }

    [Theory]
    [InlineData("ab", "Secret123!")]
    [InlineData("valid_name", "short")]
    [InlineData("bad name!", "Secret123!")]
    public async Task Register_InvalidInput_Fails(string username, string password)
    {
        var ex = await Assert.ThrowsAsync<AuthException>(() => Create().RegisterAsync(username, password));
        Assert.Equal(400, ex.StatusCode);
    }

    [Fact]
    public async Task Login_ReturnsJwt_ForValidCredentials()
    {
        var auth = Create();
        await auth.RegisterAsync("carol", "Secret123!");

        var result = await auth.LoginAsync("carol", "Secret123!");

        Assert.Equal(3, result.Token.Split('.').Length);   // header.payload.signature
        Assert.Equal("carol", result.Username);
        Assert.True(result.ExpiresAt > DateTime.UtcNow);
    }

    [Fact]
    public async Task Login_WrongPassword_Fails()
    {
        var auth = Create();
        await auth.RegisterAsync("dave", "Secret123!");

        var ex = await Assert.ThrowsAsync<AuthException>(() => auth.LoginAsync("dave", "wrong-password"));
        Assert.Equal(401, ex.StatusCode);
    }

    [Fact]
    public async Task Login_BlockedUser_Fails()
    {
        var auth = Create();
        var user = await auth.RegisterAsync("erin", "Secret123!");
        (await _testDb.Db.Users.SingleAsync(u => u.Id == user.Id)).IsBlocked = true;
        await _testDb.Db.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<AuthException>(() => auth.LoginAsync("erin", "Secret123!"));
        Assert.Equal(403, ex.StatusCode);
    }

    [Fact]
    public async Task EnsureAdmin_CreatesAdminOnce()
    {
        var auth = Create();
        await auth.EnsureAdminAsync("admin", "Admin12345!");
        await auth.EnsureAdminAsync("admin", "Admin12345!");

        var admins = await _testDb.Db.Users.Where(u => u.Role == "Admin").ToListAsync();
        Assert.Single(admins);
    }

    public void Dispose() => _testDb.Dispose();
}
