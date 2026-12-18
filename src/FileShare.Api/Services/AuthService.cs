using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Text.RegularExpressions;
using FileShare.Api.Data;
using FileShare.Api.Dtos;
using FileShare.Api.Models;
using FileShare.Api.Settings;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace FileShare.Api.Services;

public partial class AuthService : IAuthService
{
    [GeneratedRegex("^[a-zA-Z0-9_.-]{3,32}$")]
    private static partial Regex UsernameRegex();

    private readonly AppDbContext _db;
    private readonly IPasswordHasher<User> _hasher;
    private readonly JwtOptions _jwt;
    private readonly ILogger<AuthService> _log;

    public AuthService(AppDbContext db, IPasswordHasher<User> hasher,
        IOptions<JwtOptions> jwt, ILogger<AuthService> log)
    {
        _db = db;
        _hasher = hasher;
        _jwt = jwt.Value;
        _log = log;
    }

    public async Task<User> RegisterAsync(string username, string password, CancellationToken ct = default)
        => await CreateUserAsync(username, password, "User", ct);

    public async Task EnsureAdminAsync(string username, string password, CancellationToken ct = default)
    {
        var name = username.Trim().ToLowerInvariant();
        if (await _db.Users.AnyAsync(u => u.Username == name, ct)) return;
        await CreateUserAsync(username, password, "Admin", ct);
        _log.LogWarning("Создан администратор по умолчанию «{Username}». Смените пароль в production!", name);
    }

    private async Task<User> CreateUserAsync(string username, string password, string role, CancellationToken ct)
    {
        username = (username ?? "").Trim();
        if (!UsernameRegex().IsMatch(username))
            throw new AuthException("Логин: 3–32 символа (латиница, цифры, _ . -).", 400);
        if (string.IsNullOrEmpty(password) || password.Length < 8 || password.Length > 128)
            throw new AuthException("Пароль должен содержать от 8 до 128 символов.", 400);

        var normalized = username.ToLowerInvariant();
        if (await _db.Users.AnyAsync(u => u.Username == normalized, ct))
            throw new AuthException("Пользователь с таким логином уже существует.", 409);

        var user = new User
        {
            Id = Guid.NewGuid(),
            Username = normalized,
            Role = role,
            CreatedAt = DateTime.UtcNow,
        };
        // PBKDF2 (PasswordHasher из ASP.NET Core Identity): соль и параметры хранятся внутри хеша
        user.PasswordHash = _hasher.HashPassword(user, password);

        _db.Users.Add(user);
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            throw new AuthException("Пользователь с таким логином уже существует.", 409);
        }

        _log.LogInformation("Зарегистрирован пользователь {Username} ({UserId}) с ролью {Role}", user.Username, user.Id, role);
        return user;
    }

    public async Task<LoginResponse> LoginAsync(string username, string password, CancellationToken ct = default)
    {
        var normalized = (username ?? "").Trim().ToLowerInvariant();
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Username == normalized, ct);

        if (user is null)
        {
            _log.LogWarning("Неудачный вход: пользователь {Username} не найден", normalized);
            throw new AuthException("Неверный логин или пароль.", 401);
        }

        var result = _hasher.VerifyHashedPassword(user, user.PasswordHash, password ?? "");
        if (result == PasswordVerificationResult.Failed)
        {
            _log.LogWarning("Неудачный вход: неверный пароль для {Username}", normalized);
            throw new AuthException("Неверный логин или пароль.", 401);
        }

        if (user.IsBlocked)
        {
            _log.LogWarning("Вход заблокированного пользователя {Username}", normalized);
            throw new AuthException("Учётная запись заблокирована администратором.", 403);
        }

        if (result == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = _hasher.HashPassword(user, password!);
            await _db.SaveChangesAsync(ct);
        }

        var expires = DateTime.UtcNow.AddMinutes(_jwt.ExpiresMinutes);
        var token = CreateToken(user, expires);
        _log.LogInformation("Вход пользователя {Username} ({UserId})", user.Username, user.Id);
        return new LoginResponse(token, expires, user.Username, user.Role);
    }

    private string CreateToken(User user, DateTime expiresUtc)
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Name, user.Username),
            new Claim(ClaimTypes.Role, user.Role),
        };
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_jwt.Key));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var jwt = new JwtSecurityToken(_jwt.Issuer, _jwt.Audience, claims,
            notBefore: DateTime.UtcNow, expires: expiresUtc, signingCredentials: creds);
        return new JwtSecurityTokenHandler().WriteToken(jwt);
    }
}
