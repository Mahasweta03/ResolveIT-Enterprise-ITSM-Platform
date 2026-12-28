using System.IO.Compression;
using ResolveIT.Domain.Enums;

namespace ResolveIT.Infrastructure.Knowledge;

/// <summary>Checks that an upload really is the type its extension claims.</summary>
public static class DocumentFileValidator
{
    public const int MaxBytes = 20 * 1024 * 1024;
    private const long MaxUnzippedBytes = 200L * 1024 * 1024;
    private const int MaxZipEntries = 5000;

    public static bool TryValidate(string fileName, byte[] content, out KnowledgeFileType type, out string error)
    {
        type = default;
        error = string.Empty;
        if (content.Length == 0) { error = "The file is empty."; return false; }
        if (content.Length > MaxBytes) { error = "The file is larger than 20 MB."; return false; }
        switch (Path.GetExtension(fileName).ToLowerInvariant())
        {
            case ".pdf":
                type = KnowledgeFileType.Pdf;
                if (!content.AsSpan().StartsWith("%PDF-"u8)) error = "The file is not a valid PDF.";
                break;
            case ".docx":
                type = KnowledgeFileType.Docx;
                error = CheckDocx(content);
                break;
            case ".txt":
                type = KnowledgeFileType.Txt;
                if (!IsText(content)) error = "The file is not plain text.";
                break;
            default:
                error = "Choose a PDF, DOCX or TXT file.";
                break;
        }
        return error.Length == 0;
    }

    /// <summary>Removes any folder part, using both separators because the server may run on Linux.</summary>
    public static string CleanFileName(string fileName)
    {
        var name = fileName[(fileName.LastIndexOfAny(['/', '\\']) + 1)..];
        name = string.Concat(name.Where(character => !char.IsControl(character))).Trim();
        if (name.Length <= 260) return name;
        var extension = Path.GetExtension(name);
        return extension.Length < 20 ? name[..(260 - extension.Length)] + extension : name[..260];
    }

    private static string CheckDocx(byte[] content)
    {
        const string invalid = "The file is not a valid DOCX document.";
        try
        {
            using var archive = new ZipArchive(new MemoryStream(content), ZipArchiveMode.Read);
            if (archive.Entries.Count > MaxZipEntries || archive.Entries.Sum(entry => entry.Length) > MaxUnzippedBytes)
                return "The document is too large when unpacked.";
            if (archive.GetEntry("[Content_Types].xml") is null || archive.GetEntry("word/document.xml") is null) return invalid;
            return archive.Entries.Any(entry => entry.Name.Equals("vbaProject.bin", StringComparison.OrdinalIgnoreCase))
                ? "Documents that contain macros are not allowed."
                : string.Empty;
        }
        catch (InvalidDataException) { return invalid; }
    }

    private static bool IsText(byte[] content)
    {
        // UTF-16 text contains zero bytes, so it is recognised by its byte order mark.
        if (content is [0xFF, 0xFE, ..] or [0xFE, 0xFF, ..]) return content.Length % 2 == 0;
        return !content.Any(value => value < 0x20 && value is not (0x09 or 0x0A or 0x0C or 0x0D));
    }
}
