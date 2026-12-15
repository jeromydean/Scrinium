using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

public interface ISearchService
{
  Task<IEnumerable<Sheet>> SearchSheetsAsync(string query, IEnumerable<string> tokens, CancellationToken ct = default);
  Task<IEnumerable<Bundle>> SearchBundlesAsync(string query, IEnumerable<string> tokens, CancellationToken ct = default);
  Task IndexSheetAsync(Sheet sheet, IEnumerable<string> tokens, CancellationToken ct = default);
  Task IndexBundleAsync(Bundle bundle, IEnumerable<string> tokens, CancellationToken ct = default);
  Task RemoveSheetAsync(Identity sheetId, CancellationToken ct = default);
}