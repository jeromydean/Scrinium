using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Search;

/// <summary>The index entries built for some sheets, and why the others couldn't be built.</summary>
/// <param name="Entries">The entry of each sheet that could be built, by sheet id.</param>
/// <param name="Problems">Why each other sheet couldn't be built (its file, original or bundle is missing), by sheet id.</param>
public sealed record SheetIndexEntries(IReadOnlyDictionary<Identity, SheetIndexEntry> Entries, IReadOnlyDictionary<Identity, string> Problems);