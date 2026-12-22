using Scrinium.DocumentGenerator.Samples;

namespace Scrinium.DocumentGenerator.Tests;

/// <summary>Gives each dev user a fixed token named after it.</summary>
public sealed class FixedTokenSource : ISeedTokenSource
{
  /// <summary>The user's token.</summary>
  public const string UserToken = "user-token";

  /// <summary>The admin's token.</summary>
  public const string AdminToken = "admin-token";

  /// <inheritdoc />
  public Task<string> GetTokenAsync(SampleUploader uploader, CancellationToken cancellationToken) =>
    Task.FromResult(uploader == SampleUploader.Admin ? AdminToken : UserToken);
}