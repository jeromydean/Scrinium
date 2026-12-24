using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Scrinium.Core.Interfaces;
using Scrinium.Infrastructure.Storage.S3;

namespace Scrinium.Infrastructure.Tests;

public sealed class S3StorageServiceCollectionExtensionsTests
{
  [Fact]
  public void Read_EmptySection_GivesTheDefaults()
  {
    S3StorageOptions options = S3StorageServiceCollectionExtensions.Read(Configuration([]));

    Assert.Equal(new S3StorageOptions(), options);
    Assert.Null(options.ServiceUrl);
    Assert.Equal(("us-east-1", "scrinium", true), (options.Region, options.Bucket, options.ForcePathStyle));
    Assert.Equal(((string?)null, (string?)null), (options.AccessKey, options.SecretKey));
    Assert.Equal((TimeSpan.FromSeconds(60), 3), (options.AttemptTimeout, options.MaxRetries));
  }

  [Fact]
  public void Read_EverySetting_IsTaken()
  {
    S3StorageOptions options = S3StorageServiceCollectionExtensions.Read(Configuration(new()
    {
      ["ServiceUrl"] = "https://s3.example.test/",
      ["Region"] = "eu-west-1",
      ["Bucket"] = "documents",
      ["ForcePathStyle"] = "false",
      ["AccessKey"] = "test-key",
      ["SecretKey"] = "test-secret",
      ["AttemptTimeout"] = "00:00:20",
      ["MaxRetries"] = "5",
    }));

    Assert.Equal(
      new S3StorageOptions
      {
        ServiceUrl = "https://s3.example.test/",
        Region = "eu-west-1",
        Bucket = "documents",
        ForcePathStyle = false,
        AccessKey = "test-key",
        SecretKey = "test-secret",
        AttemptTimeout = TimeSpan.FromSeconds(20),
        MaxRetries = 5,
      },
      options);
  }

  [Fact]
  public void Read_BlankUrlAndKeys_CountAsNotSet()
  {
    // A deployment on AWS blanks the URL that appsettings.json sets.
    S3StorageOptions options = S3StorageServiceCollectionExtensions.Read(Configuration(new() { ["ServiceUrl"] = "", ["AccessKey"] = "", ["SecretKey"] = " " }));

    Assert.Equal(new S3StorageOptions(), options);
  }

  [Theory]
  [InlineData("Bucket", " ")]
  [InlineData("Region", "")]
  [InlineData("ServiceUrl", "localhost:8333")]
  [InlineData("ServiceUrl", "/s3")]
  [InlineData("ServiceUrl", "ftp://store.test/")]
  [InlineData("AccessKey", "only-this-key", "SecretKey")]
  [InlineData("SecretKey", "only-this-key", "AccessKey")]
  [InlineData("AttemptTimeout", "00:00:00")]
  [InlineData("AttemptTimeout", "-00:00:01")]
  [InlineData("AttemptTimeout", "soon")]
  [InlineData("MaxRetries", "-1")]
  [InlineData("MaxRetries", "11")]
  [InlineData("MaxRetries", "three")]
  [InlineData("ForcePathStyle", "maybe")]
  public void Read_InvalidSetting_ThrowsInvalidOperationExceptionNamingIt(string key, string value, string? named = null)
  {
    IConfiguration configuration = Configuration(new() { [key] = value });

    InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => S3StorageServiceCollectionExtensions.Read(configuration));

    Assert.StartsWith("Storage:S3:" + (named ?? key) + " ", ex.Message, StringComparison.Ordinal);
    Assert.DoesNotContain("only-this-key", ex.Message, StringComparison.Ordinal);
  }

  [Theory]
  [InlineData("0", 0)]
  [InlineData("10", 10)]
  public void Read_RetriesAtTheLimits_AreAccepted(string text, int expected)
  {
    Assert.Equal(expected, S3StorageServiceCollectionExtensions.Read(Configuration(new() { ["MaxRetries"] = text })).MaxRetries);
  }

  [Fact]
  public void CreateConfig_ServiceUrl_SetsTheEndpointAndTheCompatibilitySettings()
  {
    AmazonS3Config config = S3StorageServiceCollectionExtensions.CreateConfig(new S3StorageOptions
    {
      ServiceUrl = "http://store.test:8333/",
      Region = "eu-west-1",
      ForcePathStyle = true,
      MaxRetries = 4,
      AttemptTimeout = TimeSpan.FromSeconds(20),
    });

    Assert.Equal("http://store.test:8333/", config.ServiceURL);
    Assert.True(config.ForcePathStyle);
    Assert.Equal("eu-west-1", config.AuthenticationRegion);
    Assert.Equal(RequestChecksumCalculation.WHEN_REQUIRED, config.RequestChecksumCalculation);
    Assert.Equal(ResponseChecksumValidation.WHEN_REQUIRED, config.ResponseChecksumValidation);
    Assert.Equal(RequestRetryMode.Standard, config.RetryMode);
    Assert.Equal(4, config.MaxErrorRetry);
    Assert.Equal(TimeSpan.FromSeconds(20), config.Timeout);
  }

  [Fact]
  public void CreateConfig_NoServiceUrl_UsesTheRegionsEndpoint()
  {
    AmazonS3Config config = S3StorageServiceCollectionExtensions.CreateConfig(new S3StorageOptions { Region = "eu-west-1", ForcePathStyle = false });

    Assert.Null(config.ServiceURL);
    Assert.Equal(RegionEndpoint.EUWest1, config.RegionEndpoint);
    Assert.Equal("eu-west-1", config.AuthenticationRegion);
    Assert.False(config.ForcePathStyle);
  }

  [Theory]
  [InlineData("test-key", "test-secret")]
  [InlineData(null, null)]
  public void AddS3Storage_WithOrWithoutKeys_ResolvesOneS3StorageService(string? accessKey, string? secretKey)
  {
    ServiceCollection services = new();
    services.AddS3Storage(Configuration(new() { ["ServiceUrl"] = "http://store.test/", ["AccessKey"] = accessKey, ["SecretKey"] = secretKey }));

    using (ServiceProvider provider = services.BuildServiceProvider(validateScopes: true))
    {
      IStorageService storage = provider.GetRequiredService<IStorageService>();

      Assert.IsType<S3StorageService>(storage);
      Assert.Same(storage, provider.GetRequiredService<IStorageService>());
    }
  }

  [Fact]
  public void AddS3Storage_InvalidSettingsOrOptions_ThrowAtRegistration()
  {
    ServiceCollection services = new();

    Assert.Throws<InvalidOperationException>(() => services.AddS3Storage(Configuration(new() { ["Bucket"] = "" })));
    Assert.Throws<InvalidOperationException>(() => services.AddS3Storage(new S3StorageOptions { ServiceUrl = "nowhere" }));
    Assert.Empty(services);
  }

  [Fact]
  public void ToString_WithKeys_LeavesThemOut()
  {
    string text = new S3StorageOptions { AccessKey = "test-key", SecretKey = "test-secret" }.ToString();

    Assert.DoesNotContain("test-key", text, StringComparison.Ordinal);
    Assert.DoesNotContain("test-secret", text, StringComparison.Ordinal);
  }

  private static IConfiguration Configuration(Dictionary<string, string?> settings) =>
    new ConfigurationBuilder()
      .AddInMemoryCollection(settings.ToDictionary(s => S3StorageOptions.SectionName + ":" + s.Key, s => s.Value))
      .Build();
}