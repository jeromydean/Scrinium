using Microsoft.Extensions.Options;

namespace Scrinium.Infrastructure.Services.Processing;

/// <summary>
/// Limits the pages read by OCR at once in this process to <see cref="OcrOptions.Concurrency"/> (ING-12). A page holds
/// its slot from reading its PDF to writing its text layer, so straightening child processes are limited too.
/// </summary>
/// <param name="options">The processing worker's settings.</param>
public sealed class OcrGate(IOptions<ProcessingOptions> options) : ConcurrencyGate(options.Value.Ocr.Concurrency);