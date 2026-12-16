using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Scrinium.Core.Interfaces;

namespace Scrinium.Ingestion;

public class MockDocumentSplitter : IDocumentSplitter
{
  public async Task<IEnumerable<PageAssets>> SplitDocumentAsync(Stream fileStream, string fileName, CancellationToken ct = default)
  {
    // Simulate splitting into 2 pages
    List<PageAssets> pages = new List<PageAssets>();

    for (int i = 1; i <= 2; i++)
    {
      byte[] content = Encoding.UTF8.GetBytes($"This is page {i} of {fileName}");
      long size = content.Length;

      pages.Add(new PageAssets(
          SizeBytes: size,
          Extension: ".pdf", // Simulating that everything becomes PDF as per INGESTION.md
          GetHighResStreamAsync: async (token) =>
          {
            MemoryStream ms = new MemoryStream(content);
            await Task.CompletedTask;
            return ms;
          },
          GetPreviewStreamAsync: async (token) =>
          {
            // Simulating a smaller preview stream
            byte[] previewContent = Encoding.UTF8.GetBytes($"Preview of page {i}");
            return new MemoryStream(previewContent);
          },
          GetThumbnailStreamAsync: async (token) =>
          {
            // Simulating a tiny thumbnail stream
            byte[] thumbContent = Encoding.UTF8.GetBytes($"Thumb {i}");
            return new MemoryStream(thumbContent);
          }
      ));
    }

    await Task.Delay(10, ct); // Simulate some work
    return pages;
  }
}