using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>
/// Stores the shared status list (WORK-1); changes write <c>StatusDefinitionChanged</c> events. A status can't be deleted
/// while a document has it or a document type lists it.
/// </summary>
public interface IStatusRepository : IListDefinitionRepository<Status>
{
  /// <summary>Returns how many document types list each of <paramref name="ids"/>; statuses no type lists are left out.</summary>
  Task<IReadOnlyDictionary<Identity, int>> CountTypesAsync(IReadOnlyCollection<Identity> ids, CancellationToken ct = default);

  /// <summary>Returns the statuses of a document type in order, archived ones included; empty without a type.</summary>
  Task<IReadOnlyList<Status>> ListForTypeAsync(Identity? documentTypeId, CancellationToken ct = default);
}