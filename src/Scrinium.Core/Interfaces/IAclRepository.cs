using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

public interface IAclRepository
{
  Task<IEnumerable<string>> GetTokensForResourceAsync(Identity resourceId, CancellationToken ct = default);
}
