using FileShare.Api.Dtos;
using FileShare.Api.Models;

namespace FileShare.Api.Services;

public class AuthException : Exception
{
    public int StatusCode { get; }
    public AuthException(string message, int statusCode) : base(message) => StatusCode = statusCode;
}

public interface IAuthService
{
    Task<User> RegisterAsync(string username, string password, CancellationToken ct = default);
    Task<LoginResponse> LoginAsync(string username, string password, CancellationToken ct = default);
    Task EnsureAdminAsync(string username, string password, CancellationToken ct = default);
}
