using System.Text.Json.Nodes;

namespace Scrinium.Infrastructure.Search.OpenSearch;

/// <summary>One field of the OpenSearch mapping.</summary>
/// <param name="Name">The field name.</param>
/// <param name="Type">The OpenSearch type, e.g. <c>keyword</c> or <c>text</c>.</param>
/// <param name="Analyzer">The analyzer of a <c>text</c> field, or <c>null</c>.</param>
/// <param name="SearchAnalyzer">The analyzer for query text when it differs from <paramref name="Analyzer"/>, or <c>null</c>.</param>
/// <param name="Normalizer">The normalizer of a <c>keyword</c> field (e.g. for sorting ignoring case), or <c>null</c>.</param>
/// <param name="PositionIncrementGap">The positions between two values of a <c>text</c> field, or <c>null</c> for OpenSearch's default (100).</param>
public sealed record OpenSearchFieldMapping(string Name, string Type, string? Analyzer = null, string? SearchAnalyzer = null, string? Normalizer = null, int? PositionIncrementGap = null)
{
  /// <summary>The field's mapping object, e.g. <c>{"type":"text","analyzer":"english"}</c>.</summary>
  public JsonObject ToJson()
  {
    JsonObject json = new() { ["type"] = Type };
    if (Analyzer is not null)
    {
      json["analyzer"] = Analyzer;
    }

    if (SearchAnalyzer is not null)
    {
      json["search_analyzer"] = SearchAnalyzer;
    }

    if (Normalizer is not null)
    {
      json["normalizer"] = Normalizer;
    }

    if (PositionIncrementGap is int gap)
    {
      json["position_increment_gap"] = gap;
    }

    return json;
  }

  /// <summary>
  /// Whether an existing field's mapping, as <c>_mapping</c> returns it, has this type, analyzers, normalizer and position gap. A
  /// <c>text</c> field without an <c>analyzer</c> uses <c>standard</c>, and without a
  /// <c>search_analyzer</c> its <c>analyzer</c>.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="existing"/> is null.</exception>
  public bool Matches(JsonObject existing)
  {
    ArgumentNullException.ThrowIfNull(existing);

    string? type = existing["type"]?.GetValue<string>();
    string? analyzer = existing["analyzer"]?.GetValue<string>() ?? (type == "text" ? "standard" : null);
    string? searchAnalyzer = existing["search_analyzer"]?.GetValue<string>() ?? analyzer;
    string? normalizer = existing["normalizer"]?.GetValue<string>();
    int? positionGap = existing["position_increment_gap"]?.GetValue<int>();
    return type == Type
      && analyzer == Analyzer
      && searchAnalyzer == (SearchAnalyzer ?? Analyzer)
      && normalizer == Normalizer
      && positionGap == PositionIncrementGap;
  }
}