using FileShare.Api.Models;

namespace FileShare.Tests;

public class ShareLinkTests
{
    private static readonly DateTime Now = new(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Link_WithoutLimits_IsAlwaysActive()
        => Assert.True(new ShareLink().IsActive(Now));

    [Fact]
    public void Link_IsInactive_AfterExpiration()
        => Assert.False(new ShareLink { ExpiresAt = Now.AddSeconds(-1) }.IsActive(Now));

    [Fact]
    public void Link_IsActive_BeforeExpiration()
        => Assert.True(new ShareLink { ExpiresAt = Now.AddHours(1) }.IsActive(Now));

    [Fact]
    public void Link_IsInactive_WhenDownloadLimitReached()
        => Assert.False(new ShareLink { MaxDownloads = 3, DownloadCount = 3 }.IsActive(Now));

    [Fact]
    public void Link_IsActive_WhenDownloadsRemain()
        => Assert.True(new ShareLink { MaxDownloads = 3, DownloadCount = 2 }.IsActive(Now));
}
