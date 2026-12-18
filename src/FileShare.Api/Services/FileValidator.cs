using FileShare.Api.Settings;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Options;

namespace FileShare.Api.Services;

public class FileValidationException : Exception
{
    public int StatusCode { get; }
    public FileValidationException(string message, int statusCode = 400) : base(message) => StatusCode = statusCode;
}

public record ValidatedFile(string SafeName, string Extension, string MimeType);

/// <summary>
/// Проверка загружаемого файла: размер, белый список расширений,
/// соответствие заявленного MIME и магических байтов.
/// </summary>
public class FileValidator
{
    private sealed record Signature(int Offset, byte[] Bytes);

    private static readonly Dictionary<string, Signature[]> Signatures = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = new[] { new Signature(0, "%PDF-"u8.ToArray()) },
        [".png"] = new[] { new Signature(0, new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }) },
        [".jpg"] = new[] { new Signature(0, new byte[] { 0xFF, 0xD8, 0xFF }) },
        [".jpeg"] = new[] { new Signature(0, new byte[] { 0xFF, 0xD8, 0xFF }) },
        [".gif"] = new[] { new Signature(0, "GIF87a"u8.ToArray()), new Signature(0, "GIF89a"u8.ToArray()) },
        [".zip"] = ZipSignatures(),
        [".docx"] = ZipSignatures(),
        [".xlsx"] = ZipSignatures(),
        [".pptx"] = ZipSignatures(),
    };

    private static Signature[] ZipSignatures() => new[]
    {
        new Signature(0, new byte[] { 0x50, 0x4B, 0x03, 0x04 }),
        new Signature(0, new byte[] { 0x50, 0x4B, 0x05, 0x06 }),
    };

    private static readonly Dictionary<string, string[]> Mimes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = new[] { "application/pdf" },
        [".png"] = new[] { "image/png" },
        [".jpg"] = new[] { "image/jpeg", "image/pjpeg" },
        [".jpeg"] = new[] { "image/jpeg", "image/pjpeg" },
        [".gif"] = new[] { "image/gif" },
        [".zip"] = new[] { "application/zip", "application/x-zip-compressed" },
        [".docx"] = new[] { "application/vnd.openxmlformats-officedocument.wordprocessingml.document" },
        [".xlsx"] = new[] { "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" },
        [".pptx"] = new[] { "application/vnd.openxmlformats-officedocument.presentationml.presentation" },
        [".txt"] = new[] { "text/plain" },
    };

    private static readonly FileExtensionContentTypeProvider MimeProvider = new();

    private readonly StorageOptions _options;
    private readonly HashSet<string> _allowed;

    public FileValidator(IOptions<StorageOptions> options)
    {
        _options = options.Value;
        _allowed = new HashSet<string>(
            _options.AllowedExtensions.Select(e => e.StartsWith('.') ? e.ToLowerInvariant() : "." + e.ToLowerInvariant()));
    }

    public long MaxFileSize => _options.MaxFileSizeBytes;

    /// <summary>Убирает путь, управляющие и недопустимые символы. Бросает исключение, если имя пустое.</summary>
    public static string SanitizeName(string? rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
            throw new FileValidationException("Имя файла не задано.");

        // Любые разделители пути (в т.ч. Windows-стиль) отбрасываем: "../../a.pdf" -> "a.pdf"
        var name = Path.GetFileName(rawName.Replace('\\', '/'));
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Where(c => !char.IsControl(c) && !invalid.Contains(c)).ToArray())
            .Trim().TrimEnd('.', ' ');

        if (cleaned.Length == 0 || cleaned == "." || cleaned == "..")
            throw new FileValidationException("Недопустимое имя файла.");

        if (cleaned.Length > 200)
        {
            var ext = Path.GetExtension(cleaned);
            var baseName = Path.GetFileNameWithoutExtension(cleaned);
            cleaned = baseName[..Math.Max(1, 200 - ext.Length)] + ext;
        }
        return cleaned;
    }

    /// <summary>Шаг 1: проверка имени, размера, расширения и заявленного MIME.</summary>
    public ValidatedFile ValidateMetadata(string? fileName, string? clientContentType, long length)
    {
        if (length <= 0)
            throw new FileValidationException("Файл пуст.");
        if (length > _options.MaxFileSizeBytes)
            throw new FileValidationException(
                $"Файл слишком большой (максимум {_options.MaxFileSizeBytes / 1024 / 1024} МБ).", 413);

        var safeName = SanitizeName(fileName);
        var ext = Path.GetExtension(safeName).ToLowerInvariant();

        if (ext.Length == 0 || !_allowed.Contains(ext))
            throw new FileValidationException(
                $"Тип файла «{(ext.Length == 0 ? "без расширения" : ext)}» не разрешён.", 415);

        string expectedMime;
        if (Mimes.TryGetValue(ext, out var known))
        {
            expectedMime = known[0];
            var declared = NormalizeMime(clientContentType);
            if (declared.Length > 0 && declared != "application/octet-stream" && !known.Contains(declared))
                throw new FileValidationException(
                    $"MIME-тип «{declared}» не соответствует расширению {ext}.", 415);
        }
        else
        {
            expectedMime = MimeProvider.TryGetContentType(safeName, out var ct) ? ct : "application/octet-stream";
        }

        return new ValidatedFile(safeName, ext, expectedMime);
    }

    /// <summary>Шаг 2: проверка магических байтов по первым байтам содержимого.</summary>
    public void ValidateSignature(string extension, ReadOnlySpan<byte> head)
    {
        if (Signatures.TryGetValue(extension, out var signatures))
        {
            foreach (var s in signatures)
            {
                if (head.Length >= s.Offset + s.Bytes.Length &&
                    head.Slice(s.Offset, s.Bytes.Length).SequenceEqual(s.Bytes))
                    return;
            }
            throw new FileValidationException(
                $"Содержимое файла не соответствует расширению {extension}.", 415);
        }

        if (extension == ".txt" && head.Contains((byte)0))
            throw new FileValidationException("Текстовый файл содержит бинарные данные.", 415);
    }

    private static string NormalizeMime(string? mime)
    {
        if (string.IsNullOrWhiteSpace(mime)) return "";
        var idx = mime.IndexOf(';');
        return (idx >= 0 ? mime[..idx] : mime).Trim().ToLowerInvariant();
    }
}
