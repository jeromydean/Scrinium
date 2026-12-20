using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>
/// Names one sheet's document in the search index. The index files a sheet under its bundle, so a
/// sheet that moved has its old document under its old bundle until that document is deleted.
/// </summary>
/// <param name="BundleId">The bundle the document is filed under.</param>
/// <param name="SheetId">The sheet.</param>
public sealed record SheetDocumentKey(Identity BundleId, Identity SheetId);