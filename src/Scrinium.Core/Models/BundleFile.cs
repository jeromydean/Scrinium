using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>One original file of a bundle (UI-14). A converted file is described by its original.</summary>
/// <param name="SourceFileId">The original's id.</param>
/// <param name="FileName">The original's file name.</param>
/// <param name="ContentType">The original's media type.</param>
/// <param name="SizeBytes">The original's size in bytes.</param>
/// <param name="PageCount">The file's page count (the conversion's for a converted file), or <c>null</c> when not known.</param>
public sealed record BundleFile(Identity SourceFileId, string FileName, string ContentType, long SizeBytes, int? PageCount);