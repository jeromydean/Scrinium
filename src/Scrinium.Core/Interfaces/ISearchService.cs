using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

public interface ISearchService
{
  Task<IEnumerable<Sheet>> SearchSheetsAsync(string query, CancellationToken ct = default);
  Task<IEnumerable<Bundle>> SearchBundlesAsync(string query, CancellationToken ct = default);
  Task IndexSheetAsync(Sheet sheet, CancellationToken ct = default);
  Task RemoveSheetAsync(Identity sheetId, CancellationToken ct = default);
}