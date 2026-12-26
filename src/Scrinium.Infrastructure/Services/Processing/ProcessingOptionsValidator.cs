using System.Globalization;
using Microsoft.Extensions.Options;
using Scrinium.Core.Ingestion;

namespace Scrinium.Infrastructure.Services.Processing;

/// <summary>Checks <see cref="ProcessingOptions"/> when the processing worker starts; each error names its setting.</summary>
public sealed class ProcessingOptionsValidator : IValidateOptions<ProcessingOptions>
{
  /// <summary>The setting behind <see cref="OcrOptions.Concurrency"/>.</summary>
  public const string OcrConcurrencyKey = ProcessingOptions.SectionName + ":" + nameof(ProcessingOptions.Ocr) + ":" + nameof(OcrOptions.Concurrency);

  /// <summary>The setting behind <see cref="ProcessingOptions.UploadConcurrency"/>.</summary>
  public const string UploadConcurrencyKey = ProcessingOptions.SectionName + ":" + nameof(ProcessingOptions.UploadConcurrency);

  /// <summary>The setting behind <see cref="BarcodeOptions.Formats"/>.</summary>
  public const string BarcodeFormatsKey = ProcessingOptions.SectionName + ":" + nameof(ProcessingOptions.Barcodes) + ":" + nameof(BarcodeOptions.Formats);

  /// <inheritdoc/>
  public ValidateOptionsResult Validate(string? name, ProcessingOptions options)
  {
    ArgumentNullException.ThrowIfNull(options);
    List<string> errors = [];
    RequireAtLeastOne(OcrConcurrencyKey, options.Ocr.Concurrency, errors);
    RequireAtLeastOne(UploadConcurrencyKey, options.UploadConcurrency, errors);
    RequireBarcodeTypes(options.Barcodes.Formats, errors);
    return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
  }

  private static void RequireBarcodeTypes(IReadOnlyList<string> names, List<string> errors)
  {
    foreach (string name in names.Where(n => !BarcodeTypes.TryParse(n, out _)))
    {
      errors.Add($"{BarcodeFormatsKey} has the unknown barcode type '{name}'. Known types: {string.Join(", ", BarcodeTypes.All)}.");
    }
  }

  private static void RequireAtLeastOne(string key, int value, List<string> errors)
  {
    if (value < 1)
    {
      errors.Add(string.Create(CultureInfo.InvariantCulture, $"{key} must be at least 1, but is {value}."));
    }
  }
}