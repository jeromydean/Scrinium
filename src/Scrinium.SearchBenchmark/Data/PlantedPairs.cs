namespace Scrinium.SearchBenchmark.Data;

/// <summary>
/// Plants word pairs in some bundles (SEARCH-24), so searches for two words on different pages have a known answer.
/// The words are longer than every <see cref="Vocabulary"/> word, so nothing else contains them. Like the rest of
/// the data, a bundle's pair depends only on the seed and the bundle.
/// </summary>
public static class PlantedPairs
{
  /// <summary>How many different pairs there are.</summary>
  public const int Count = 20;

  private const long PairSalt = 1;
  private const long PlacementSalt = 2;
  private const long PageSalt = 3;

  /// <summary>The first word of pair number <paramref name="pair"/>.</summary>
  public static string FirstWord(int pair) => "zz" + Vocabulary.WordFor(pair);

  /// <summary>The second word of pair number <paramref name="pair"/>.</summary>
  public static string SecondWord(int pair) => "xx" + Vocabulary.WordFor(pair);

  /// <summary>
  /// The pair planted in <paramref name="bundle"/>, or <c>null</c>. A bundle of one sheet holds both words on its page
  /// or only the first.
  /// </summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static PlantedPair? For(DataShape shape, BenchBundle bundle)
  {
    ArgumentNullException.ThrowIfNull(shape);
    ArgumentNullException.ThrowIfNull(bundle);
    if (Draw(shape, bundle, 0) >= shape.PlantedShare)
    {
      return null;
    }

    int pair = (int)(Draw(shape, bundle, PairSalt) * Count);
    double page = Draw(shape, bundle, PageSalt);
    int anyPage = (int)(page * bundle.SheetCount);
    int placement = (int)(Draw(shape, bundle, PlacementSalt) * 4);
    if (bundle.SheetCount == 1 && placement is 1 or 2)
    {
      placement = placement == 1 ? 0 : 3;
    }

    return placement switch
    {
      0 => new PlantedPair(pair, PlantedPlacement.SamePage, anyPage, anyPage),
      1 => AcrossPageBreak(pair, (int)(page * (bundle.SheetCount - 1))),
      2 => new PlantedPair(pair, PlantedPlacement.FarApart, 0, bundle.SheetCount - 1),
      _ => new PlantedPair(pair, PlantedPlacement.FirstWordOnly, anyPage, null),
    };
  }

  /// <summary>The text of page <paramref name="page"/> with the planted words added to <paramref name="text"/>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
  public static string AddTo(string text, PlantedPair? planted, int page)
  {
    ArgumentNullException.ThrowIfNull(text);
    if (planted is null)
    {
      return text;
    }

    string first = FirstWord(planted.Pair);
    string second = SecondWord(planted.Pair);
    return planted.Placement switch
    {
      PlantedPlacement.SamePage when page == planted.FirstPage => string.Join(' ', text, first, second),
      PlantedPlacement.AcrossPageBreak when page == planted.FirstPage => string.Join(' ', text, first),
      PlantedPlacement.AcrossPageBreak when page == planted.SecondPage => string.Join(' ', second, text),
      PlantedPlacement.FarApart when page == planted.FirstPage => string.Join(' ', first, text),
      PlantedPlacement.FarApart when page == planted.SecondPage => string.Join(' ', text, second),
      PlantedPlacement.FirstWordOnly when page == planted.FirstPage => string.Join(' ', first, text),
      _ => text,
    };
  }

  private static PlantedPair AcrossPageBreak(int pair, int firstPage) =>
    new(pair, PlantedPlacement.AcrossPageBreak, firstPage, firstPage + 1);

  private static double Draw(DataShape shape, BenchBundle bundle, long salt) =>
    StableHash.Draw(shape.Seed, StableHash.Purpose.Planted, bundle.Index, salt);
}