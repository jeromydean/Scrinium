namespace Scrinium.Infrastructure.Services.Processing;

/// <summary>Settings of the Ocr stage (ING-3), under <c>Processing:Ocr</c>. The OCR language is set in the Tika config.</summary>
public sealed class OcrOptions
{
  /// <summary>The default of <see cref="MinTextLayerChars"/>, from the ING-3 spike (<c>docs/benchmarks/ING-3.md</c>).</summary>
  public const int DefaultMinTextLayerChars = 20;

  /// <summary>
  /// The fewest letters and digits a PDF page's text layer needs to be kept without OCR. A page with fewer
  /// (e.g. a scan with only a "Page 1" stamp in its text layer) is read by OCR too, and the text with more
  /// letters and digits is kept.
  /// </summary>
  public int MinTextLayerChars { get; set; } = DefaultMinTextLayerChars;

  /// <summary>
  /// How many pages are read by OCR at once, across all jobs of the process (ING-12). At least 1. The default is the most
  /// forks Tika starts by itself; raise it together with Tika's <c>pipes.numClients</c> (<c>docker/README.md</c>, "Sizing
  /// the processing worker").
  /// </summary>
  public int Concurrency { get; set; } = 4;

  /// <summary>
  /// How long the stage reads pages before it commits them and renews the job's lease, so a long scan never
  /// outlives its lease. <c>null</c> (the default) means a third of <see cref="ProcessingOptions.LeaseDuration"/>.
  /// </summary>
  public TimeSpan? BatchDuration { get; set; }

  /// <summary>The batch duration to use with a lease of <paramref name="leaseDuration"/>.</summary>
  public TimeSpan BatchDurationFor(TimeSpan leaseDuration) => BatchDuration ?? leaseDuration / 3;
}