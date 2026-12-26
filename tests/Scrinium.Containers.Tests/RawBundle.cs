namespace Scrinium.Containers.Tests;

/// <summary>A bundle for <see cref="RawSheets"/>: its properties are copied onto each of its <see cref="Pages"/> sheets.</summary>
/// <param name="Token">The one access token that may see it.</param>
/// <param name="DocumentType">Its document type id, or <c>null</c>.</param>
/// <param name="Tags">Its tag ids.</param>
/// <param name="Uploader">Its uploader's principal id.</param>
/// <param name="UploadedAt">When it was uploaded.</param>
/// <param name="Pages">How many sheets it has.</param>
/// <param name="ContentType">Its file's content type.</param>
public sealed record RawBundle(string Token, string? DocumentType, IReadOnlyList<string> Tags, string Uploader, DateTimeOffset UploadedAt, int Pages = 1, string ContentType = "application/pdf")
{
  /// <summary>The bundle's id. Two with the same id are two uploads into one bundle.</summary>
  public Guid Id { get; init; } = Guid.CreateVersion7();

  /// <summary>Its status's id (WORK-1), or <c>null</c>.</summary>
  public string? Status { get; init; }

  /// <summary>Its assignee's principal id (WORK-1), or <c>null</c>.</summary>
  public string? AssignedTo { get; init; }

  /// <summary>Its document date (WORK-1), or <c>null</c>.</summary>
  public DateOnly? DocumentDate { get; init; }

  /// <summary>Its due date (WORK-1), or <c>null</c>.</summary>
  public DateOnly? DueDate { get; init; }

  /// <summary>Its expiry date (WORK-1), or <c>null</c>.</summary>
  public DateOnly? ExpiresDate { get; init; }

  /// <summary>Its file's metadata pairs as the index holds them, e.g. <c>author=Alex Morgan</c>.</summary>
  public IReadOnlyList<string> FileMeta { get; init; } = [];
}