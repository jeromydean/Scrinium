using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace Scrinium.Infrastructure.Search.OpenSearch;

/// <summary>
/// The main query for the text typed in the search box. The text goes to <c>simple_query_string</c>, which is lenient, has no
/// field syntax, and offers <c>|</c> (or), <c>+</c> (and), <c>-word</c>, <c>"phrase"</c>, <c>word*</c> and
/// parentheses. SEARCH-9's words <c>AND</c>, <c>OR</c> and <c>NOT</c> are rewritten to those symbols
/// first (<see cref="Rewrite"/>). Access, filters and the collapse stay in the request's filters, so
/// nothing typed widens what a user sees.
/// </summary>
public static class OpenSearchMainQuery
{
  /// <summary>
  /// The <c>simple_query_string</c> operators turned on: no fuzzy (<c>~</c>), slop or near, which
  /// SEARCH-9's syntax doesn't offer.
  /// </summary>
  public const string Flags = "AND|OR|NOT|PREFIX|PHRASE|PRECEDENCE|WHITESPACE|ESCAPE";

  /// <summary>How much more a title word weighs than one in page text (POC-5).</summary>
  public const int TitleBoost = 3;

  /// <summary>
  /// The score added to a sheet whose title matches the whole query (POC-5). <see cref="TitleBoost"/> alone can't put
  /// a title match first: few documents have a title yet, and each copies it to all its sheets, so a title word's
  /// inverse document frequency is small. A fixed amount well above usual text scores ranks title matches first,
  /// still ordered by their text score among themselves.
  /// </summary>
  public const int TitleMatchBonus = 100;

  /// <summary>
  /// The fields a word of the search box text may match on a sheet; the title is boosted by <see cref="TitleBoost"/>. On a
  /// bundle's entry <see cref="OpenSearchFields.BundleTextField"/> takes the place of the page text.
  /// </summary>
  public static IReadOnlyList<string> SearchFields { get; } =
  [
    OpenSearchFields.TitleField + "^" + TitleBoost.ToString(CultureInfo.InvariantCulture),
    OpenSearchFields.PageTextField,
    OpenSearchFields.BarcodesField,
    OpenSearchFields.FileNameField,
    OpenSearchFields.FileTitleField,
    OpenSearchFields.FileAuthorField,
    OpenSearchFields.FileSubjectField,
    OpenSearchFields.FileKeywordsField,
    OpenSearchFields.FileMetaTextField,
  ];

  /// <summary>
  /// Builds the main query. A blank text matches every document (<c>match_all</c>). Otherwise the
  /// rewritten text is searched over <see cref="SearchFields"/>, every word required
  /// unless joined by <c>OR</c>; when the whole text is one whole number from 1 to
  /// <see cref="long.MaxValue"/>, <c>doc_number</c> is searched too.
  /// </summary>
  /// <param name="userQuery">The text typed in the search box.</param>
  /// <param name="textField">
  /// Where the pages' words are: <see cref="OpenSearchFields.PageTextField"/> on sheets, <see cref="OpenSearchFields.BundleTextField"/>
  /// on bundles' entries (SEARCH-24).
  /// </param>
  /// <exception cref="ArgumentException"><paramref name="textField"/> is blank.</exception>
  public static JsonObject Build(string? userQuery, string textField = OpenSearchFields.PageTextField)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(textField);
    if (string.IsNullOrWhiteSpace(userQuery))
    {
      return new JsonObject { ["match_all"] = new JsonObject() };
    }

    JsonArray fields = new();
    foreach (string field in SearchFields)
    {
      fields.Add(field == OpenSearchFields.PageTextField ? textField : field);
    }

    if (IsDocumentNumber(userQuery))
    {
      fields.Add(OpenSearchFields.DocNumberField);
    }

    return new JsonObject
    {
      ["simple_query_string"] = new JsonObject
      {
        ["query"] = Rewrite(userQuery),
        ["fields"] = fields,
        ["default_operator"] = "and",
        ["flags"] = Flags,
        // A word can't fail the search on a number field (doc_number); it just doesn't match there.
        ["lenient"] = true,
      },
    };
  }

  /// <summary>
  /// Returns the <c>should</c> clause that adds <see cref="TitleMatchBonus"/> when the title matches the whole query,
  /// or <c>null</c> without a query.
  /// </summary>
  public static JsonObject? BuildTitleBonus(string? userQuery)
  {
    if (string.IsNullOrWhiteSpace(userQuery))
    {
      return null;
    }

    return new JsonObject
    {
      ["constant_score"] = new JsonObject
      {
        ["filter"] = new JsonObject
        {
          ["simple_query_string"] = new JsonObject
          {
            ["query"] = Rewrite(userQuery),
            ["fields"] = new JsonArray(OpenSearchFields.TitleField),
            ["default_operator"] = "and",
            ["flags"] = Flags,
          },
        },
        ["boost"] = TitleMatchBonus,
      },
    };
  }

  /// <summary>
  /// Rewrites SEARCH-9's operator words for <c>simple_query_string</c>: outside double quotes, a
  /// whitespace-separated <c>OR</c> becomes <c>|</c>, <c>AND</c> becomes <c>+</c>, and <c>NOT</c> becomes a
  /// <c>-</c> on the word after it (a trailing <c>NOT</c> is dropped). Only uppercase words are
  /// operators. Everything else, including text inside quotes (an unclosed quote runs to the end), is
  /// kept as typed; whitespace runs become one space.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="userQuery"/> is null.</exception>
  public static string Rewrite(string userQuery)
  {
    ArgumentNullException.ThrowIfNull(userQuery);

    List<string> output = [];
    bool negateNext = false;
    foreach (string token in SplitOutsideQuotes(userQuery))
    {
      switch (token)
      {
        case "OR":
          output.Add("|");
          break;
        case "AND":
          output.Add("+");
          break;
        case "NOT":
          negateNext = true;
          continue;
        default:
          output.Add(negateNext ? "-" + token : token);
          break;
      }

      negateNext = false;
    }

    return string.Join(' ', output);
  }

  // Splits at whitespace that isn't inside double quotes; the quotes stay in the tokens.
  private static List<string> SplitOutsideQuotes(string text)
  {
    List<string> tokens = [];
    StringBuilder current = new();
    bool inQuotes = false;
    foreach (char c in text)
    {
      if (c == '"')
      {
        inQuotes = !inQuotes;
      }

      if (!inQuotes && char.IsWhiteSpace(c))
      {
        if (current.Length > 0)
        {
          tokens.Add(current.ToString());
          current.Clear();
        }

        continue;
      }

      current.Append(c);
    }

    if (current.Length > 0)
    {
      tokens.Add(current.ToString());
    }

    return tokens;
  }

  // Only digits: no sign, no spaces inside, no decimal point; long.MaxValue at most.
  private static bool IsDocumentNumber(string userQuery) =>
    long.TryParse(userQuery.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long number) && number >= 1;
}