using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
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

  [Fact]
  public void AddProcessingOptions_BarcodesNotConfigured_ReadsTheDefaultTypes()
  {
    using (ServiceProvider services = Services([]))
    {
      BarcodeOptions barcodes = services.GetRequiredService<IOptions<ProcessingOptions>>().Value.Barcodes;

      Assert.True(barcodes.Enabled);
      Assert.Equal(BarcodeTypes.Default, barcodes.TypesToRead());
    }
  }

  [Fact]
  public void AddProcessingOptions_BarcodesConfigured_ReplacesTheDefaultTypes()
  {
    using (ServiceProvider services = Services(new() { ["Processing:Barcodes:Enabled"] = "false", ["Processing:Barcodes:Formats:0"] = "itf", ["Processing:Barcodes:Formats:1"] = "Qr" }))
    {
      services.GetRequiredService<IStartupValidator>().Validate();
      BarcodeOptions barcodes = services.GetRequiredService<IOptions<ProcessingOptions>>().Value.Barcodes;

      Assert.False(barcodes.Enabled);
      Assert.Equal([BarcodeType.Itf, BarcodeType.Qr], barcodes.TypesToRead());
    }
  }

  [Fact]
  public void AddProcessingOptions_UnknownBarcodeType_FailsAtStartupNamingTheSettingAndTheKnownTypes()
  {
    using (ServiceProvider services = Services(new() { ["Processing:Barcodes:Formats:0"] = "Qr", ["Processing:Barcodes:Formats:1"] = "Code218" }))
    {
      OptionsValidationException ex = Assert.Throws<OptionsValidationException>(() => services.GetRequiredService<IStartupValidator>().Validate());

      string failure = Assert.Single(ex.Failures);
      Assert.StartsWith("Processing:Barcodes:Formats has the unknown barcode type 'Code218'. Known types: Code128, ", failure, StringComparison.Ordinal);
    }
  }

  private static ServiceProvider Services(Dictionary<string, string?> settings) =>
    new ServiceCollection()
      .AddProcessingOptions(new ConfigurationBuilder().AddInMemoryCollection(settings).Build())
      .BuildServiceProvider();
}