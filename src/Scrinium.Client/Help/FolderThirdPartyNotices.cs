namespace Scrinium.Client.Help;

/// <summary>
/// Reads <c>third-party/</c> next to the app (the build copies it there, see <c>third-party/README.md</c>): its
/// <c>README.md</c> as the overview, then every file in <c>licenses/</c> by name.
/// </summary>
public sealed class FolderThirdPartyNotices : IThirdPartyNotices
{
  /// <summary>The folder's name next to the app.</summary>
  public const string FolderName = "third-party";

  /// <summary>The overview's name in the list.</summary>
  public const string OverviewName = "Overview";

  private const string OverviewFile = "README.md";
  private const string LicensesFolder = "licenses";

  private readonly string _root;

  /// <summary>Reads the given folder.</summary>
  /// <param name="root">The <c>third-party</c> folder; it may be missing, then nothing is listed.</param>
  /// <exception cref="ArgumentException"><paramref name="root"/> is blank.</exception>
  public FolderThirdPartyNotices(string root)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(root);
    _root = Path.GetFullPath(root);
  }

  public Task<IReadOnlyList<ThirdPartyNotice>> ListAsync(CancellationToken ct = default)
  {
    ct.ThrowIfCancellationRequested();
    List<ThirdPartyNotice> notices = [];
    if (File.Exists(Path.Combine(_root, OverviewFile)))
    {
      notices.Add(new ThirdPartyNotice(OverviewName, OverviewFile));
    }

    string licenses = Path.Combine(_root, LicensesFolder);
    if (Directory.Exists(licenses))
    {
      foreach (string file in Directory.EnumerateFiles(licenses).Select(Path.GetFileName).OfType<string>().Order(StringComparer.OrdinalIgnoreCase))
      {
        notices.Add(new ThirdPartyNotice(file, LicensesFolder + "/" + file));
      }
    }

    return Task.FromResult<IReadOnlyList<ThirdPartyNotice>>(notices);
  }

  public async Task<string> ReadAsync(ThirdPartyNotice notice, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(notice);
    IReadOnlyList<ThirdPartyNotice> listed = await ListAsync(ct);
    if (!listed.Any(n => string.Equals(n.Path, notice.Path, StringComparison.Ordinal)))
    {
      throw new ArgumentException("'" + notice.Path + "' is not one of the shipped notices.", nameof(notice));
    }

    return await File.ReadAllTextAsync(Path.Combine(_root, notice.Path), ct);
  }
}