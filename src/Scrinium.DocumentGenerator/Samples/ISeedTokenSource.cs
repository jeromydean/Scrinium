namespace Scrinium.DocumentGenerator.Samples;

/// <summary>Gives the seeder a bearer token for each dev user, renewing it when it is about to expire.</summary>
public interface ISeedTokenSource
{
  /// <summary>A valid access token for <paramref name="uploader"/>.</summary>
  Task<string> GetTokenAsync(SampleUploader uploader, CancellationToken cancellationToken);
}