namespace Scrinium.SearchBenchmark.Data;

/// <summary>
/// The shape of the synthetic data. Everything is derived from these values and <see cref="Seed"/>, so
/// the same shape always gives the same bundles, tokens and text. The defaults are SEARCH-7's.
/// </summary>
public sealed record DataShape
{
  /// <summary>The largest vocabulary <see cref="Vocabulary.WordFor"/> can spell.</summary>
  public const int MaxVocabularySize = 130_321;

  /// <summary>How many sheets to generate.</summary>
  public int Sheets { get; init; } = 10_000_000;

  /// <summary>The seed every random choice is derived from.</summary>
  public int Seed { get; init; } = 7;

  /// <summary>The mean number of sheets in a bundle (log-normal, clamped to 1..<see cref="MaxBundleSize"/>).</summary>
  public double MeanBundleSize { get; init; } = 10;

  /// <summary>The most sheets a bundle has.</summary>
  public int MaxBundleSize { get; init; } = 1000;

  /// <summary>How many containers there are; their sizes follow a Zipf distribution.</summary>
  public int Containers { get; init; } = 200;

  /// <summary>How many users there are.</summary>
  public int Users { get; init; } = 5000;

  /// <summary>How many department tokens there are.</summary>
  public int Departments { get; init; } = 200;

  /// <summary>How many role tokens there are, wide roles included (the admin role is extra).</summary>
  public int Roles { get; init; } = 50;

  /// <summary>How many of the roles are wide: each is granted on about half the containers.</summary>
  public int WideRoles { get; init; } = 4;

  /// <summary>The share of users who also hold one wide role (the broad profile).</summary>
  public double WideRoleUserShare { get; init; } = 0.03;

  /// <summary>The share of users who hold the admin role, granted everywhere (the everything profile).</summary>
  public double AdminUserShare { get; init; } = 0.01;

  /// <summary>The share of bundles whose own token list replaces their container's.</summary>
  public double OverrideShare { get; init; } = 0.05;

  /// <summary>The mean number of words on a page (uniform from half to one and a half times this).</summary>
  public int WordsPerPage { get; init; } = 150;

  /// <summary>How many distinct words the page text uses (Zipf distribution).</summary>
  public int VocabularySize { get; init; } = 50_000;

  /// <summary>The Zipf exponent of the word distribution.</summary>
  public double ZipfExponent { get; init; } = 1.0;

  /// <summary>How many document types there are (POC-6; Zipf, 10% of bundles have none).</summary>
  public int DocumentTypes { get; init; } = 30;

  /// <summary>How many tags there are (POC-6; 0 to 3 per bundle, Zipf).</summary>
  public int Tags { get; init; } = 300;

  /// <summary>How many uploaders there are (POC-6; one per bundle, Zipf).</summary>
  public int Uploaders { get; init; } = 500;

  /// <summary>
  /// The share of very long bundles (SEARCH-24): from <see cref="LongBundleMinimum"/> to <see cref="MaxBundleSize"/>
  /// sheets, the first of them exactly <see cref="MaxBundleSize"/>. 0 leaves every size as the log-normal draw gives it.
  /// </summary>
  public double LongBundleShare { get; init; }

  /// <summary>The share of bundles with a planted word pair (SEARCH-24, <see cref="PlantedPairs"/>); 0 plants none.</summary>
  public double PlantedShare { get; init; }

  /// <summary>The fewest sheets of a very long bundle.</summary>
  public const int LongBundleMinimum = 100;

  /// <summary>Checks that the values make sense together.</summary>
  /// <exception cref="ArgumentException">A value is out of range; the message names it.</exception>
  public void Validate()
  {
    Require(Sheets >= 1, "Sheets must be at least 1.");
    Require(MeanBundleSize >= 1, "MeanBundleSize must be at least 1.");
    Require(MaxBundleSize >= MeanBundleSize, "MaxBundleSize must be at least MeanBundleSize.");
    Require(Containers >= 1, "Containers must be at least 1.");
    Require(Users >= 1, "Users must be at least 1.");
    Require(Departments >= 3, "Departments must be at least 3.");
    Require(WideRoles >= 0, "WideRoles must not be negative.");
    Require(Roles >= WideRoles + 3, "Roles must be at least WideRoles + 3.");
    Require(WideRoleUserShare is >= 0 and <= 1, "WideRoleUserShare must be from 0 to 1.");
    Require(AdminUserShare is >= 0 and <= 1, "AdminUserShare must be from 0 to 1.");
    Require(OverrideShare is >= 0 and <= 1, "OverrideShare must be from 0 to 1.");
    Require(WordsPerPage >= 2, "WordsPerPage must be at least 2.");
    Require(VocabularySize is >= 100 and <= MaxVocabularySize, $"VocabularySize must be from 100 to {MaxVocabularySize}.");
    Require(ZipfExponent > 0, "ZipfExponent must be positive.");
    Require(DocumentTypes >= 1, "DocumentTypes must be at least 1.");
    Require(Tags >= 1, "Tags must be at least 1.");
    Require(Uploaders >= 1, "Uploaders must be at least 1.");
    Require(LongBundleShare is >= 0 and <= 1, "LongBundleShare must be from 0 to 1.");
    Require(LongBundleShare == 0 || MaxBundleSize >= LongBundleMinimum, $"MaxBundleSize must be at least {LongBundleMinimum} when LongBundleShare is set.");
    Require(PlantedShare is >= 0 and <= 1, "PlantedShare must be from 0 to 1.");
  }

  private static void Require(bool condition, string message)
  {
    if (!condition)
    {
      throw new ArgumentException(message);
    }
  }
}