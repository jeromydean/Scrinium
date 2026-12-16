using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>Identity-aware search projection.</summary>
public interface ISearchService
{
  /// <summary>Searches sheets visible to any of <paramref name="tokens"/>. No tokens returns nothing.</summary>
  Task<IEnumerable<Sheet>> SearchSheetsAsync(string query, IEnumerable<string> tokens, CancellationToken ct = default);

  /// <summary>Searches bundles visible to any of <paramref name="tokens"/>. No tokens returns nothing.</summary>
  Task<IEnumerable<Bundle>> SearchBundlesAsync(string query, IEnumerable<string> tokens, CancellationToken ct = default);

  /// <summary>Indexes a sheet using its <see cref="Sheet.AllowedAccessTokens"/>.</summary>
  Task IndexSheetAsync(Sheet sheet, CancellationToken ct = default);

  /// <summary>Indexes a bundle using its <see cref="Bundle.AllowedAccessTokens"/>.</summary>
  Task IndexBundleAsync(Bundle bundle, CancellationToken ct = default);

  Task RemoveSheetAsync(Identity sheetId, CancellationToken ct = default);
}