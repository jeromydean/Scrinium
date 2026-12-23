namespace Scrinium.Client.Help;

/// <summary>Reads the license and notice texts shipped with the app (HELP-1).</summary>
public interface IThirdPartyNotices
{
  /// <summary>Lists the texts: the overview first, then each license file by name. Empty when none shipped.</summary>
  /// <param name="ct">Cancels the listing.</param>
  Task<IReadOnlyList<ThirdPartyNotice>> ListAsync(CancellationToken ct = default);

  /// <summary>Returns one listed text.</summary>
  /// <param name="notice">A notice <see cref="ListAsync"/> returned.</param>
  /// <param name="ct">Cancels the read.</param>
  /// <exception cref="ArgumentNullException"><paramref name="notice"/> is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="notice"/> is not one of the listed texts.</exception>
  /// <exception cref="IOException">The file could not be read.</exception>
  Task<string> ReadAsync(ThirdPartyNotice notice, CancellationToken ct = default);
}