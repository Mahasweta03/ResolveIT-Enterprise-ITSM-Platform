namespace ResolveIT.Application.Services;

/// <summary>Stores uploaded files under generated keys. User-supplied names are never used as paths.</summary>
public interface IDocumentStorage
{
    Task<string> SaveAsync(Stream content, CancellationToken cancellationToken);
    /// <exception cref="FileNotFoundException">There is no file with this key.</exception>
    Stream OpenRead(string storageKey);
    void Delete(string storageKey);
}
