using System.Threading;
using System.Threading.Tasks;

namespace Scrinium.Core.Interfaces;

public interface IOutboxMessageHandler
{
  string MessageType { get; }
  Task HandleAsync(string payload, CancellationToken ct);
}