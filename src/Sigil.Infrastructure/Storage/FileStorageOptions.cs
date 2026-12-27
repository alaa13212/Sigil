namespace Sigil.Infrastructure.Storage;

/// <summary>Where files are kept. Read from the section <c>Storage</c>.</summary>
internal class FileStorageOptions
{
    public const string Section = "Storage";

    public FileStorageType Type { get; set; } = FileStorageType.Local;

    /// <summary>Directory of the local files. A relative one starts at the directory of the application.</summary>
    public string Path { get; set; } = "data/files";

    public S3StorageOptions S3 { get; set; } = new();
}

internal enum FileStorageType
{
    Local,
    S3,
}

internal class S3StorageOptions
{
    public string? Bucket { get; set; }

    public string? Region { get; set; }

    /// <summary>Address of a service other than that of Amazon.</summary>
    public string? ServiceUrl { get; set; }

    /// <summary>Without it, the credentials come from the environment, as in every AWS tool.</summary>
    public string? AccessKey { get; set; }

    public string? SecretKey { get; set; }

    /// <summary>Put in front of every key, for a bucket that is used for other things too.</summary>
    public string? Prefix { get; set; }
}
