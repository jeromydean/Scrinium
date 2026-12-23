using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>One sheet of a bundle, reduced to the file it shows and where its page text came from (UI-14).</summary>
/// <param name="SourceFileId">The source file whose page the sheet shows (a conversion for converted files).</param>
/// <param name="Source">Where the page's text came from; <c>null</c> when it was not extracted yet.</param>
public sealed record SheetTextSource(Identity SourceFileId, PageTextSource? Source);