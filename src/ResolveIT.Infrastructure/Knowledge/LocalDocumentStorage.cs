using ResolveIT.Application.Services;

namespace ResolveIT.Infrastructure.Knowledge;

public sealed class LocalDocumentStorage : IDocumentStorage
{
    private readonly string _root;

    public LocalDocumentStorage(string? configuredPath)
    {
        // The default is outside the project folder, so documents are not committed, served or synced with it.
        _root = Path.GetFullPath(string.IsNullOrWhiteSpace(configuredPath)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
                Environment.SpecialFolderOption.Create), "ResolveIT", "documents")
            : configuredPath);
    }

    public async Task<string> SaveAsync(Stream content, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_root);
        var key = Guid.NewGuid().ToString("N");
        try
        {
            await using var file = new FileStream(PathFor(key), FileMode.CreateNew, FileAccess.Write);
            await content.CopyToAsync(file, cancellationToken);
        }
        catch
        {
            Delete(key);
            throw;
        }
        return key;
    }

    public Stream OpenRead(string storageKey)
    {
        try { return new FileStream(PathFor(storageKey), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete); }
        catch (DirectoryNotFoundException error) { throw new FileNotFoundException("The stored file is missing.", error); }
    }

    public void Delete(string storageKey)
    {
        var path = PathFor(storageKey);
        if (File.Exists(path)) File.Delete(path);
    }

    private string PathFor(string storageKey) =>
        // Only generated keys are accepted, so a key can never point outside the storage folder.
        Guid.TryParseExact(storageKey, "N", out var key)
            ? Path.Combine(_root, key.ToString("N"))
            : throw new ArgumentException("Invalid storage key.", nameof(storageKey));
}
