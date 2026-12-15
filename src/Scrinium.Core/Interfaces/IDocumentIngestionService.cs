using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

public interface IDocumentIngestionService
{
    Task<Identity> IngestDocumentAsync(Stream fileStream, string fileName, Identity bundleId, IEnumerable<string> tokens, CancellationToken ct = default);
}
