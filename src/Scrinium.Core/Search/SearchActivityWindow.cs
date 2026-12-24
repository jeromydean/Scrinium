namespace Scrinium.Core.Search;

/// <summary>The last <see cref="SearchActivity.Window"/> of search calls (ADMIN-4).</summary>
/// <param name="ReadAt">When it was read (UTC).</param>
/// <param name="BucketLength">How long each bucket is.</param>
/// <param name="Buckets">The completed buckets, oldest first, without gaps; the current, unfinished one is left out.</param>
public sealed record SearchActivityWindow(DateTime ReadAt, TimeSpan BucketLength, IReadOnlyList<SearchActivityBucket> Buckets);