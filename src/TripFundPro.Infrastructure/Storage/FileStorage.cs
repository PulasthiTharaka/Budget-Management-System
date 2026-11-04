using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using TripFundPro.Application.Abstractions;

namespace TripFundPro.Infrastructure.Storage;

public sealed class FileStorageOptions
{
    public const string Section = "FileStorage";

    /// <summary>"Local" (default) or "AzureBlob".</summary>
    public string Provider { get; set; } = "Local";

    /// <summary>Root folder for the Local provider. Relative paths are resolved against the app's content root.</summary>
    public string LocalRootPath { get; set; } = "App_Data/receipts";

    public string? AzureConnectionString { get; set; }
    public string AzureContainer { get; set; } = "receipts";
}

/// <summary>Stores receipts on the local disk (or a mounted volume). Good for development and single-server hosting.</summary>
internal sealed class LocalFileStorage(string rootPath) : IFileStorage
{
    private readonly string _root = Path.GetFullPath(rootPath);

    public async Task SaveAsync(string key, Stream content, string contentType, CancellationToken cancellationToken = default)
    {
        var path = Resolve(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        await content.CopyToAsync(file, cancellationToken);
    }

    public Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken = default)
    {
        var path = Resolve(key);
        Stream? stream = File.Exists(path)
            ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true)
            : null;
        return Task.FromResult(stream);
    }

    public Task DeleteAsync(string key, CancellationToken cancellationToken = default)
    {
        var path = Resolve(key);
        if (File.Exists(path)) File.Delete(path);
        return Task.CompletedTask;
    }

    /// <summary>Maps a key to a path and refuses anything that would escape the root (path traversal).</summary>
    private string Resolve(string key)
    {
        var full = Path.GetFullPath(Path.Combine(_root, key.Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Invalid storage key.");
        return full;
    }
}

/// <summary>Stores receipts in a private Azure Blob Storage container.</summary>
internal sealed class AzureBlobFileStorage(BlobContainerClient container) : IFileStorage
{
    private int _containerReady;

    public async Task SaveAsync(string key, Stream content, string contentType, CancellationToken cancellationToken = default)
    {
        await EnsureContainerAsync(cancellationToken);
        await container.GetBlobClient(key).UploadAsync(content,
            new BlobUploadOptions { HttpHeaders = new BlobHttpHeaders { ContentType = contentType } }, cancellationToken);
    }

    public async Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken = default)
    {
        try
        {
            return await container.GetBlobClient(key).OpenReadAsync(cancellationToken: cancellationToken);
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }

    public async Task DeleteAsync(string key, CancellationToken cancellationToken = default) =>
        await container.GetBlobClient(key).DeleteIfExistsAsync(cancellationToken: cancellationToken);

    private async Task EnsureContainerAsync(CancellationToken ct)
    {
        if (Interlocked.CompareExchange(ref _containerReady, 1, 0) == 0)
            await container.CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: ct);
    }
}
