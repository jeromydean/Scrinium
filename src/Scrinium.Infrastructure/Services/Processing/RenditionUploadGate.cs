using Microsoft.Extensions.Options;

namespace Scrinium.Infrastructure.Services.Processing;

/// <summary>
/// Limits the rendition files the Split stage stores at once in this process to
/// <see cref="ProcessingOptions.UploadConcurrency"/> (STOR-6).
/// </summary>
/// <param name="options">The processing worker's settings.</param>
public sealed class RenditionUploadGate(IOptions<ProcessingOptions> options) : ConcurrencyGate(options.Value.UploadConcurrency);