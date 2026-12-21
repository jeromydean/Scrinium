using System.Text;
using Scrinium.Core.Interfaces;

namespace Scrinium.Ingestion.Tests;

/// <summary>
/// A converter for pipeline tests: every call returns a small distinct stand-in PDF
/// (<see cref="PdfFor"/>). It records the bytes and extension of each call, and throws the queued
/// failures first, one per call.
/// </summary>
public sealed class FakeDocumentConverter : IDocumentConverter
{
  /// <summary>Thrown by the next calls, one per call, until the queue is empty.</summary>
  public Queue<Exception> Failures { get; } = new();

  /// <summary>Every call: the bytes it got and the extension.</summary>
  public List<(byte[] Content, string Extension)> Calls { get; } = [];

  /// <summary>The PDF the given call (1-based) returns.</summary>
  public static byte[] PdfFor(int call) =>
    Encoding.ASCII.GetBytes("%PDF-1.7 converted " + call.ToString(System.Globalization.CultureInfo.InvariantCulture));

  /// <inheritdoc />
  public async Task<ConvertedDocument> ConvertToPdfAsync(Stream content, string extension, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(content);
    ArgumentNullException.ThrowIfNull(extension);
    using (MemoryStream copy = new())
    {
      await content.CopyToAsync(copy, ct);
      Calls.Add((copy.ToArray(), extension));
    }

    if (Failures.TryDequeue(out Exception? failure))
    {
      throw failure;
    }

    return new ConvertedDocument(new MemoryStream(PdfFor(Calls.Count)));
  }
}