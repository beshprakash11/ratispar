using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Sas;
using Microsoft.Extensions.Options;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Options;

namespace ratisparapi.Infrastructure.Storage;

/// <summary>Optional S3-compatible provider (AWS S3, Cloudflare R2, MinIO, Wasabi...). Downloads are served via short-lived presigned URLs.</summary>
public sealed class S3StorageService : IStorageService, IDisposable
{
    private readonly AmazonS3Client _client;
    private readonly string _bucket;
    private readonly StoragePaths _paths;

    public S3StorageService(IOptions<FileStorageOptions> options, StoragePaths paths)
    {
        var o = options.Value.S3;
        if (string.IsNullOrWhiteSpace(o.Bucket) || string.IsNullOrWhiteSpace(o.AccessKey) || string.IsNullOrWhiteSpace(o.SecretKey))
            throw new InvalidOperationException("FileStorage:S3 requires Bucket, AccessKey and SecretKey.");
        var config = new AmazonS3Config { ForcePathStyle = o.ForcePathStyle };
        if (!string.IsNullOrWhiteSpace(o.ServiceUrl)) config.ServiceURL = o.ServiceUrl;
        if (!string.IsNullOrWhiteSpace(o.Region)) config.RegionEndpoint = RegionEndpoint.GetBySystemName(o.Region);
        _client = new AmazonS3Client(new BasicAWSCredentials(o.AccessKey, o.SecretKey), config);
        _bucket = o.Bucket;
        _paths = paths;
    }

    public string ProviderName => "S3";

    public async Task SaveFileAsync(string key, string localPath, string contentType, CancellationToken ct = default) =>
        await _client.PutObjectAsync(new PutObjectRequest { BucketName = _bucket, Key = key, FilePath = localPath, ContentType = contentType }, ct);

    public async Task<Stream?> OpenReadAsync(string key, CancellationToken ct = default)
    {
        try { return (await _client.GetObjectAsync(_bucket, key, ct)).ResponseStream; }
        catch (AmazonS3Exception e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound) { return null; }
    }

    public string? TryGetLocalPath(string key) => null;

    public Task<string?> GetPresignedUrlAsync(string key, TimeSpan lifetime, CancellationToken ct = default) =>
        Task.FromResult<string?>(_client.GetPreSignedURL(new GetPreSignedUrlRequest
        {
            BucketName = _bucket, Key = key, Verb = HttpVerb.GET, Expires = DateTime.UtcNow.Add(lifetime)
        }));

    public async Task<string> DownloadToTempAsync(string key, CancellationToken ct = default)
    {
        var dest = Path.Combine(_paths.TemporaryRoot, "scratch", $"{Guid.NewGuid():N}{Path.GetExtension(key)}");
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        using var response = await _client.GetObjectAsync(_bucket, key, ct);
        await using var file = File.Create(dest);
        await response.ResponseStream.CopyToAsync(file, ct);
        return dest;
    }

    public async Task<bool> ExistsAsync(string key, CancellationToken ct = default)
    {
        try { await _client.GetObjectMetadataAsync(_bucket, key, ct); return true; }
        catch (AmazonS3Exception e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound) { return false; }
    }

    public async Task DeleteAsync(string key, CancellationToken ct = default) => await _client.DeleteObjectAsync(_bucket, key, ct);

    public void Dispose() => _client.Dispose();
}

/// <summary>Optional Azure Blob Storage provider. Downloads are served via short-lived SAS URLs (requires a shared-key connection string).</summary>
public sealed class AzureBlobStorageService : IStorageService
{
    private readonly BlobContainerClient _container;
    private readonly StoragePaths _paths;

    public AzureBlobStorageService(IOptions<FileStorageOptions> options, StoragePaths paths)
    {
        var o = options.Value.AzureBlob;
        if (string.IsNullOrWhiteSpace(o.ConnectionString) || string.IsNullOrWhiteSpace(o.Container))
            throw new InvalidOperationException("FileStorage:AzureBlob requires ConnectionString and Container.");
        _container = new BlobContainerClient(o.ConnectionString, o.Container);
        _container.CreateIfNotExists(PublicAccessType.None);
        _paths = paths;
    }

    public string ProviderName => "AzureBlob";

    public async Task SaveFileAsync(string key, string localPath, string contentType, CancellationToken ct = default) =>
        await _container.GetBlobClient(key).UploadAsync(localPath, new BlobUploadOptions { HttpHeaders = new BlobHttpHeaders { ContentType = contentType } }, ct);

    public async Task<Stream?> OpenReadAsync(string key, CancellationToken ct = default)
    {
        var blob = _container.GetBlobClient(key);
        return await blob.ExistsAsync(ct) ? await blob.OpenReadAsync(cancellationToken: ct) : null;
    }

    public string? TryGetLocalPath(string key) => null;

    public Task<string?> GetPresignedUrlAsync(string key, TimeSpan lifetime, CancellationToken ct = default)
    {
        var blob = _container.GetBlobClient(key);
        if (!blob.CanGenerateSasUri) return Task.FromResult<string?>(null);
        return Task.FromResult<string?>(blob.GenerateSasUri(BlobSasPermissions.Read, DateTimeOffset.UtcNow.Add(lifetime)).ToString());
    }

    public async Task<string> DownloadToTempAsync(string key, CancellationToken ct = default)
    {
        var dest = Path.Combine(_paths.TemporaryRoot, "scratch", $"{Guid.NewGuid():N}{Path.GetExtension(key)}");
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        await _container.GetBlobClient(key).DownloadToAsync(dest, ct);
        return dest;
    }

    public async Task<bool> ExistsAsync(string key, CancellationToken ct = default) => await _container.GetBlobClient(key).ExistsAsync(ct);

    public async Task DeleteAsync(string key, CancellationToken ct = default) =>
        await _container.GetBlobClient(key).DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, cancellationToken: ct);
}
