using System.Globalization;
using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Scrinium.Core.Interfaces;

namespace Scrinium.Infrastructure.Storage.S3;

/// <summary>Registers blob storage on an S3-compatible store (D10).</summary>
public static class S3StorageServiceCollectionExtensions
{
  private const int MostRetries = 10;

  /// <summary>
  /// Registers <see cref="IStorageService"/> on the store named in <paramref name="configuration"/>'s
  /// <see cref="S3StorageOptions.SectionName"/> section, which is checked now, so a bad setting stops startup.
  /// </summary>
  /// <param name="services">The service collection.</param>
  /// <param name="configuration">The app's configuration.</param>
  /// <returns><paramref name="services"/>.</returns>
  /// <exception cref="ArgumentNullException"><paramref name="services"/> or <paramref name="configuration"/> is null.</exception>
  /// <exception cref="InvalidOperationException">A setting is missing or invalid; the message names it.</exception>
  public static IServiceCollection AddS3Storage(this IServiceCollection services, IConfiguration configuration)
  {
    ArgumentNullException.ThrowIfNull(services);

    return services.AddS3Storage(Read(configuration));
  }

  /// <summary>Registers <see cref="IStorageService"/> and its <see cref="IAmazonS3"/> client, both singletons.</summary>
  /// <param name="services">The service collection.</param>
  /// <param name="options">The store.</param>
  /// <returns><paramref name="services"/>.</returns>
  /// <exception cref="ArgumentNullException"><paramref name="services"/> or <paramref name="options"/> is null.</exception>
  /// <exception cref="InvalidOperationException">An option is invalid; the message names its setting.</exception>
  public static IServiceCollection AddS3Storage(this IServiceCollection services, S3StorageOptions options)
  {
    ArgumentNullException.ThrowIfNull(services);
    ArgumentNullException.ThrowIfNull(options);
    Check(options);

    services.AddSingleton<IAmazonS3>(_ => CreateClient(options));
    services.AddSingleton<IStorageService>(provider => new S3StorageService(provider.GetRequiredService<IAmazonS3>(), options.Bucket));
    return services;
  }

  /// <summary>Reads and checks the <see cref="S3StorageOptions.SectionName"/> section. A blank URL or key counts as not set.</summary>
  /// <param name="configuration">The app's configuration.</param>
  /// <exception cref="ArgumentNullException"><paramref name="configuration"/> is null.</exception>
  /// <exception cref="InvalidOperationException">A setting is invalid; the message names it.</exception>
  public static S3StorageOptions Read(IConfiguration configuration)
  {
    ArgumentNullException.ThrowIfNull(configuration);

    IConfigurationSection section = configuration.GetSection(S3StorageOptions.SectionName);
    S3StorageOptions defaults = new();
    S3StorageOptions options = new()
    {
      ServiceUrl = NullIfBlank(section["ServiceUrl"]),
      Region = section["Region"] ?? defaults.Region,
      Bucket = section["Bucket"] ?? defaults.Bucket,
      ForcePathStyle = ReadBool(section, "ForcePathStyle", defaults.ForcePathStyle),
      AccessKey = NullIfBlank(section["AccessKey"]),
      SecretKey = NullIfBlank(section["SecretKey"]),
      AttemptTimeout = ReadTimeSpan(section, "AttemptTimeout", defaults.AttemptTimeout),
      MaxRetries = ReadInt(section, "MaxRetries", defaults.MaxRetries),
    };
    Check(options);
    return options;
  }

  /// <summary>
  /// The SDK client's settings: its own standard retries (backoff, jitter and a retry quota) and per-attempt timeout,
  /// and the plainest requests, because several S3-compatible stores reject the SDK's default checksums.
  /// </summary>
  /// <param name="options">The store.</param>
  /// <exception cref="ArgumentNullException"><paramref name="options"/> is null.</exception>
  public static AmazonS3Config CreateConfig(S3StorageOptions options)
  {
    ArgumentNullException.ThrowIfNull(options);

    AmazonS3Config config = new()
    {
      ForcePathStyle = options.ForcePathStyle,
      RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
      ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED,
      RetryMode = RequestRetryMode.Standard,
      MaxErrorRetry = options.MaxRetries,
      Timeout = options.AttemptTimeout,
    };

    // The SDK takes one or the other: setting either clears the other.
    if (options.ServiceUrl is null)
    {
      config.RegionEndpoint = RegionEndpoint.GetBySystemName(options.Region);
    }
    else
    {
      config.ServiceURL = options.ServiceUrl;
    }

    config.AuthenticationRegion = options.Region;
    return config;
  }

  private static AmazonS3Client CreateClient(S3StorageOptions options)
  {
    AmazonS3Config config = CreateConfig(options);
    return options.AccessKey is not null && options.SecretKey is not null
      ? new AmazonS3Client(new BasicAWSCredentials(options.AccessKey, options.SecretKey), config)
      : new AmazonS3Client(config);
  }

  private static void Check(S3StorageOptions options)
  {
    if (string.IsNullOrWhiteSpace(options.Bucket))
    {
      throw Invalid(nameof(options.Bucket), "is blank.");
    }

    if (string.IsNullOrWhiteSpace(options.Region))
    {
      throw Invalid(nameof(options.Region), "is blank.");
    }

    if (options.ServiceUrl is not null
      && !(Uri.TryCreate(options.ServiceUrl, UriKind.Absolute, out Uri? url) && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps)))
    {
      throw Invalid(nameof(options.ServiceUrl), "is not an absolute http or https URL.");
    }

    if (string.IsNullOrWhiteSpace(options.AccessKey) != string.IsNullOrWhiteSpace(options.SecretKey))
    {
      string missing = string.IsNullOrWhiteSpace(options.AccessKey) ? nameof(options.AccessKey) : nameof(options.SecretKey);
      throw Invalid(missing, "is not set, but the other key is. Set both, or neither for the default credential chain.");
    }

    if (options.AttemptTimeout <= TimeSpan.Zero)
    {
      throw Invalid(nameof(options.AttemptTimeout), "is not positive.");
    }

    if (options.MaxRetries is < 0 or > MostRetries)
    {
      throw Invalid(nameof(options.MaxRetries), "is not between 0 and 10.");
    }
  }

  private static bool ReadBool(IConfigurationSection section, string key, bool fallback)
  {
    string? text = section[key];
    if (text is null)
    {
      return fallback;
    }

    return bool.TryParse(text, out bool value) ? value : throw Invalid(key, "is not true or false.");
  }

  private static int ReadInt(IConfigurationSection section, string key, int fallback)
  {
    string? text = section[key];
    if (text is null)
    {
      return fallback;
    }

    return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
      ? value
      : throw Invalid(key, "is not a whole number.");
  }

  private static TimeSpan ReadTimeSpan(IConfigurationSection section, string key, TimeSpan fallback)
  {
    string? text = section[key];
    if (text is null)
    {
      return fallback;
    }

    return TimeSpan.TryParse(text, CultureInfo.InvariantCulture, out TimeSpan value)
      ? value
      : throw Invalid(key, "is not a time span (hh:mm:ss).");
  }

  private static string? NullIfBlank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;

  private static InvalidOperationException Invalid(string key, string problem) =>
    new(S3StorageOptions.SectionName + ":" + key + " " + problem);
}