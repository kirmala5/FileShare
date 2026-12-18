using FileShare.Api.Services;

namespace FileShare.Tests;

public class FileValidatorTests
{
    private static FileValidator Create(long max = 1024 * 1024) =>
        new(TestHelpers.Storage("unused", max));

    [Theory]
    [InlineData("../../etc/passwd.txt", "passwd.txt")]
    [InlineData("..\\..\\windows\\evil.pdf", "evil.pdf")]
    [InlineData("/var/www/report.pdf", "report.pdf")]
    [InlineData("  report.pdf  ", "report.pdf")]
    public void SanitizeName_RemovesPathParts(string raw, string expected)
        => Assert.Equal(expected, FileValidator.SanitizeName(raw));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("..")]
    public void SanitizeName_RejectsEmptyNames(string raw)
        => Assert.Throws<FileValidationException>(() => FileValidator.SanitizeName(raw));

    [Fact]
    public void ValidateMetadata_RejectsDisallowedExtension()
    {
        var ex = Assert.Throws<FileValidationException>(
            () => Create().ValidateMetadata("virus.exe", "application/octet-stream", 100));
        Assert.Equal(415, ex.StatusCode);
    }

    [Fact]
    public void ValidateMetadata_RejectsTooLargeFile()
    {
        var ex = Assert.Throws<FileValidationException>(
            () => Create(1000).ValidateMetadata("a.pdf", "application/pdf", 1001));
        Assert.Equal(413, ex.StatusCode);
    }

    [Fact]
    public void ValidateMetadata_RejectsEmptyFile()
        => Assert.Throws<FileValidationException>(() => Create().ValidateMetadata("a.pdf", "application/pdf", 0));

    [Fact]
    public void ValidateMetadata_RejectsMimeMismatch()
        => Assert.Throws<FileValidationException>(() => Create().ValidateMetadata("a.pdf", "image/png", 10));

    [Fact]
    public void ValidateMetadata_AcceptsOctetStream()
    {
        var v = Create().ValidateMetadata("a.pdf", "application/octet-stream", 10);
        Assert.Equal("application/pdf", v.MimeType);
        Assert.Equal(".pdf", v.Extension);
    }

    [Fact]
    public void ValidateSignature_AcceptsRealPdf()
        => Create().ValidateSignature(".pdf", TestHelpers.PdfBytes);

    [Fact]
    public void ValidateSignature_RejectsPdfPretendingToBePng()
        => Assert.Throws<FileValidationException>(() => Create().ValidateSignature(".png", TestHelpers.PdfBytes));

    [Fact]
    public void ValidateSignature_RejectsBinaryTxt()
        => Assert.Throws<FileValidationException>(() => Create().ValidateSignature(".txt", new byte[] { 65, 0, 66 }));
}
