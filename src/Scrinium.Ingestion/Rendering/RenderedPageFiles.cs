namespace Scrinium.Ingestion.Rendering;

/// <summary>The files rendered for one page, by name inside the output directory; <c>null</c> for a kind that wasn't rendered.</summary>
/// <param name="SourceIndex">The 0-based page.</param>
/// <param name="Thumbnail">The thumbnail's file name.</param>
/// <param name="Page">The page PDF's file name.</param>
/// <param name="Preview">The preview's file name.</param>
public sealed record RenderedPageFiles(int SourceIndex, string? Thumbnail, string? Page, string? Preview);