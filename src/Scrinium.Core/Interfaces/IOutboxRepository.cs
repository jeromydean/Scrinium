using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

public interface IOutboxRepository
{
  Task AddAsync(OutboxMessage message, CancellationToken ct = default);
  Task<IEnumerable<OutboxMessage>> GetUnprocessedAsync(int batchSize, CancellationToken ct = default);
  Task MarkAsProcessedAsync(Identity id, CancellationToken ct = default);
}