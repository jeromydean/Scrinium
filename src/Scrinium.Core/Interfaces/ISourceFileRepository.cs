using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>Reads and writes source files (original uploads and their PDF conversions).</summary>
public interface ISourceFileRepository
{
  /// <summary>Returns a source file, or <c>null</c>.</summary>
  Task<SourceFile?> GetByIdAsync(Identity id, CancellationToken ct = default);

  /// <summary>Returns an original upload with this content hash, or <c>null</c>.</summary>
  Task<SourceFile?> FindOriginalByContentHashAsync(string contentHash, CancellationToken ct = default);

  /// <summary>Adds a source file. Saves immediately.</summary>
  Task AddAsync(SourceFile sourceFile, CancellationToken ct = default);

  /// <summary>Adds the text of some pages. Saves immediately.</summary>
  Task AddPageTextsAsync(IEnumerable<PageText> pageTexts, CancellationToken ct = default);
}