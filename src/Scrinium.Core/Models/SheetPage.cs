using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>The page of a source file that a sheet shows, and the bundle the sheet is in.</summary>
/// <param name="BundleId">The bundle the sheet belongs to now.</param>
/// <param name="SourceFileId">The source file the page is in.</param>
/// <param name="SourceIndex">The page's 0-based index in the source file.</param>
public sealed record SheetPage(Identity BundleId, Identity SourceFileId, int SourceIndex);