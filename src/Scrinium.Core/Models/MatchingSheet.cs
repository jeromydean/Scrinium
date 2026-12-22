using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>One sheet of a bundle that matched a search, as the index has it.</summary>
/// <param name="SheetId">The sheet.</param>
/// <param name="Position">Its position in the bundle when it was indexed (sparse; see <see cref="Sheet.Position"/>).</param>
public sealed record MatchingSheet(Identity SheetId, long Position);