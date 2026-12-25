using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Scrinium.Infrastructure.Services.Processing;

namespace Scrinium.Infrastructure.Tests;

public sealed class ProcessingOptionsTests
{
  [Fact]
  public void AddProcessingOptions_NothingConfigured_UsesTheDefaultLimits()
  {
    using (ServiceProvider services = Services([]))
    {
      services.GetRequiredService<IStartupValidator>().Validate();

      Assert.Equal(2, services.GetRequiredService<IOptions<ProcessingOptions>>().Value.Concurrency);
      Assert.Equal(4, services.GetRequiredService<OcrGate>().Limit);
      Assert.Equal(16, services.GetRequiredService<RenditionUploadGate>().Limit);
    }
  }

  [Fact]
  public void AddProcessingOptions_LimitsConfigured_SizesTheSharedGates()
  {
    using (ServiceProvider services = Services(new() { ["Processing:Ocr:Concurrency"] = "12", ["Processing:UploadConcurrency"] = "1" }))
    {
      services.GetRequiredService<IStartupValidator>().Validate();

      Assert.Equal(12, services.GetRequiredService<OcrGate>().Limit);
      Assert.Equal(1, services.GetRequiredService<RenditionUploadGate>().Limit);
      Assert.Same(services.GetRequiredService<OcrGate>(), services.GetRequiredService<OcrGate>());
    }
  }

  [Theory]
  [InlineData("Processing:Ocr:Concurrency", "0")]
  [InlineData("Processing:Ocr:Concurrency", "-1")]
  [InlineData("Processing:UploadConcurrency", "0")]
  [InlineData("Processing:UploadConcurrency", "-1")]
  public void AddProcessingOptions_LimitBelowOne_FailsAtStartupNamingTheSetting(string key, string value)
  {
    using (ServiceProvider services = Services(new() { [key] = value }))
    {
      // What the host runs before it starts any service (ValidateOnStart).
      OptionsValidationException ex = Assert.Throws<OptionsValidationException>(() => services.GetRequiredService<IStartupValidator>().Validate());

      Assert.Equal($"{key} must be at least 1, but is {value}.", Assert.Single(ex.Failures));
    }
  }

  private static ServiceProvider Services(Dictionary<string, string?> settings) =>
    new ServiceCollection()
      .AddProcessingOptions(new ConfigurationBuilder().AddInMemoryCollection(settings).Build())
      .BuildServiceProvider();
}