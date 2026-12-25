using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Scrinium.Infrastructure.Services.Processing;

/// <summary>Registers the processing worker's settings.</summary>
public static class ProcessingServiceCollectionExtensions
{
  /// <summary>
  /// Binds <see cref="ProcessingOptions"/> to its configuration section, validates it when the host starts, and adds the
  /// limits every job of the process shares: <see cref="OcrGate"/> and <see cref="RenditionUploadGate"/>.
  /// </summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static IServiceCollection AddProcessingOptions(this IServiceCollection services, IConfiguration configuration)
  {
    ArgumentNullException.ThrowIfNull(services);
    ArgumentNullException.ThrowIfNull(configuration);

    services.AddOptions<ProcessingOptions>().Bind(configuration.GetSection(ProcessingOptions.SectionName)).ValidateOnStart();
    services.AddSingleton<IValidateOptions<ProcessingOptions>, ProcessingOptionsValidator>();
    services.AddSingleton<OcrGate>();
    services.AddSingleton<RenditionUploadGate>();
    return services;
  }
}