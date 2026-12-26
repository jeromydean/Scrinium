namespace Scrinium.SearchBenchmark.Data;

/// <summary>The word pair planted in one bundle.</summary>
/// <param name="Pair">The pair's number, from 0.</param>
/// <param name="Placement">Where the two words are.</param>
/// <param name="FirstPage">The page of the first word, from 0.</param>
/// <param name="SecondPage">The page of the second word, or <c>null</c> when it isn't there.</param>
public sealed record PlantedPair(int Pair, PlantedPlacement Placement, int FirstPage, int? SecondPage);