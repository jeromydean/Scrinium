namespace Scrinium.Containers.Tests;

/// <summary>A bundle for <see cref="RawSheets"/>: its properties are copied onto each of its <see cref="Pages"/> sheets.</summary>
/// <param name="Token">The one access token that may see it.</param>
/// <param name="DocumentType">Its document type id, or <c>null</c>.</param>
/// <param name="Tags">Its tag ids.</param>
/// <param name="Uploader">Its uploader's principal id.</param>
/// <param name="UploadedAt">When it was uploaded.</param>
/// <param name="Pages">How many sheets it has.</param>
/// <param name="ContentType">Its file's content type.</param>
/// <param name="Anchored">
/// Whether its first sheet is the bundle's anchor (<c>bundle_anchor</c>, POC-6). <c>false</c> for a second upload into
/// a bundle (the same <see cref="Id"/>), whose anchor came with the first.
/// </param>
public sealed record RawBundle(string Token, string? DocumentType, IReadOnlyList<string> Tags, string Uploader, DateTimeOffset UploadedAt, int Pages = 1, string ContentType = "application/pdf", bool Anchored = true)
{
  /// <summary>The bundle's id.</summary>
  public Guid Id { get; init; } = Guid.CreateVersion7();
}