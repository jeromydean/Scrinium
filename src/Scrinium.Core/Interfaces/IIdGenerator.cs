using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>
/// Makes the ids of new rows. Production code never makes an id on its own, so tests can fix which
/// id each new row gets.
/// </summary>
public interface IIdGenerator
{
  /// <summary>Returns a new, unique id.</summary>
  Identity NewId();
}