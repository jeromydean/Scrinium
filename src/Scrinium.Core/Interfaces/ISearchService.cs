using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Scrinium.Core.Models;

namespace Scrinium.Core.Interfaces;

public interface ISearchService
{
  Task<IEnumerable<Sheet>> SearchSheetsAsync(string query, CancellationToken ct = default);
  Task<IEnumerable<Bundle>> SearchBundlesAsync(string query, CancellationToken ct = default);
}
