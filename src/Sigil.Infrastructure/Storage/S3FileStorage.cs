using System.Net;
using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;
using Sigil.Application.Interfaces;

namespace Sigil.Infrastructure.Storage;

internal sealed class S3FileStorage : IFileStorage, IDisposable
{
    private readonly AmazonS3Client _client;
    private readonly string _bucket;
    private readonly string _prefix;

    public S3FileStorage(IOptions<FileStorageOptions> options)
    {
        var s3 = options.Value.S3;
        _bucket = s3.Bucket is { Length: > 0 } bucket ? bucket : throw new InvalidOperationException("Set Storage:S3:Bucket to keep files in S3.");
        _prefix = s3.Prefix is { Length: > 0 } prefix ? prefix.TrimEnd('/') + "/" : "";

        var config = new AmazonS3Config
        {
            // Other services than Amazon's do not know the newer checksums
            RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
            ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED,
            Timeout = TimeSpan.FromSeconds(30),
            MaxErrorRetry = 1,
        };
        if (s3.ServiceUrl is { Length: > 0 } url)
        {
            config.ServiceURL = url;
            config.ForcePathStyle = true;
            config.AuthenticationRegion = s3.Region is { Length: > 0 } ? s3.Region : "us-east-1";
        }
        else if (s3.Region is { Length: > 0 } region)
        {
            config.RegionEndpoint = RegionEndpoint.GetBySystemName(region);
        }

        _client = s3.AccessKey is { Length: > 0 } accessKey
            ? new AmazonS3Client(new BasicAWSCredentials(accessKey, s3.SecretKey ?? ""), config)
            : new AmazonS3Client(config);
    }

    public Task SaveAsync(string key, Stream content, CancellationToken ct = default) =>
        _client.PutObjectAsync(new PutObjectRequest { BucketName = _bucket, Key = _prefix + key, InputStream = content, AutoCloseStream = false }, ct);

    public async Task<Stream?> OpenAsync(string key, CancellationToken ct = default)
    {
        try
        {
            return (await _client.GetObjectAsync(_bucket, _prefix + key, ct)).ResponseStream;
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound && ex.ErrorCode != "NoSuchBucket")
        {
            return null;
        }
    }

    public Task DeleteAsync(string key, CancellationToken ct = default) => _client.DeleteObjectAsync(_bucket, _prefix + key, ct);

    public void Dispose() => _client.Dispose();
}
