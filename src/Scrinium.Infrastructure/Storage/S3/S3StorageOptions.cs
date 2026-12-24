namespace Scrinium.Infrastructure.Storage.S3;

/// <summary>
/// Which S3-compatible store holds the blobs, read from the <c>Storage:S3</c> configuration section by
/// <see cref="S3StorageServiceCollectionExtensions.Read"/>.
/// </summary>
public sealed record S3StorageOptions
{
  /// <summary>The configuration section these options are read from.</summary>
  public const string SectionName = "Storage:S3";

  /// <summary>The store's URL, e.g. <c>http://localhost:8333/</c>, or <c>null</c> for AWS S3 in <see cref="Region"/>.</summary>
  public string? ServiceUrl { get; init; }

  /// <summary>The region requests are signed for, and AWS's endpoint when there is no <see cref="ServiceUrl"/>.</summary>
  public string Region { get; init; } = "us-east-1";

  /// <summary>The bucket. It must exist: the apps never create it.</summary>
  public string Bucket { get; init; } = "scrinium";

  /// <summary>Whether the bucket goes in the URL's path rather than its host name, as most S3-compatible stores need.</summary>
  public bool ForcePathStyle { get; init; } = true;

  /// <summary>
  /// The access key. Set together with <see cref="SecretKey"/>, or leave both out for the AWS SDK's default
  /// credential chain. Never in <c>appsettings.json</c>: use user-secrets or environment variables.
  /// </summary>
  public string? AccessKey { get; init; }

  /// <summary>The secret key of <see cref="AccessKey"/>.</summary>
  public string? SecretKey { get; init; }

  /// <summary>How long one attempt may take to send its request and receive the response headers.</summary>
  public TimeSpan AttemptTimeout { get; init; } = TimeSpan.FromSeconds(60);

  /// <summary>Retries after the first attempt.</summary>
  public int MaxRetries { get; init; } = 3;

  /// <summary>Names the store without its keys, so logging the options can't leak them.</summary>
  public override string ToString() => $"{SectionName} {ServiceUrl ?? Region}, bucket {Bucket}";
}