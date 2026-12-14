using System.Threading.Tasks;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

public interface IRepository<T> where T : class
{
  Task<T?> GetByIdAsync(Identity id, CancellationToken ct = default);
  Task<IEnumerable<T>> GetAllAsync(CancellationToken ct = default);
  Task AddAsync(T entity, CancellationToken ct = default);
  Task UpdateAsync(T entity, CancellationToken ct = default);
  Task DeleteAsync(Identity id, CancellationToken ct = default);
}

public interface IBundleRepository : IRepository<Bundle>
{
  Task<Bundle?> GetWithSheetsAsync(Identity id, CancellationToken ct = default);
}

public interface ISheetRepository : IRepository<Sheet>
{
  Task<IEnumerable<Sheet>> GetByBundleIdAsync(Identity bundleId, CancellationToken ct = default);
}
