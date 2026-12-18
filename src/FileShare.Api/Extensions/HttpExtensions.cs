using System.Security.Claims;

namespace FileShare.Api.Extensions;

public static class HttpExtensions
{
    public static Guid GetUserId(this ClaimsPrincipal p)
        => Guid.Parse(p.FindFirstValue(ClaimTypes.NameIdentifier)
                      ?? throw new InvalidOperationException("Missing user id claim."));

    public static bool TryGetUserId(this ClaimsPrincipal p, out Guid id)
        => Guid.TryParse(p.FindFirstValue(ClaimTypes.NameIdentifier), out id);

    public static bool IsAdmin(this ClaimsPrincipal p) => p.IsInRole("Admin");

    public static string GetIp(this HttpContext c) => c.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    /// <summary>
    /// Range-запросы (докачка) не должны накручивать счётчик скачиваний:
    /// считаем только запросы без Range либо начинающиеся с нулевого байта.
    /// </summary>
    public static bool CountsAsNewDownload(this HttpRequest r)
    {
        var range = r.GetTypedHeaders().Range;
        if (range is null) return true;
        return range.Ranges.Any(x => x.From is null or 0);
    }
}
