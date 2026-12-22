using Scrinium.Infrastructure.Search.Solr;

namespace Scrinium.Infrastructure.Tests;

public sealed class SolrMainQueryTests
{
  private const string TextFields = "page_text file_name file_title file_author file_subject file_keywords file_meta_text";

  [Theory]
  [InlineData("invoice")]
  [InlineData("acme (invoice OR receipt) -draft")]
  [InlineData("\"due date\" inv*")]
  [InlineData("{!lucene}*:*")]
  public void Build_Words_SendsTheTextAsTypedToEdismaxOverTheTextFields(string userQuery)
  {
    SolrMainQuery main = SolrMainQuery.Build(userQuery);

    Assert.Equal(userQuery, main.Query);
    Assert.Equal(
      [
        new("defType", "edismax"),
        new("qf", TextFields),
        new("uf", "-*"),
        new("q.op", "AND"),
        new("lowercaseOperators", "false"),
        new("tie", "0.1"),
      ],
      main.Parameters);
  }

  [Theory]
  [InlineData("10423")]
  [InlineData(" 1 ")]
  [InlineData("9223372036854775807")]
  public void Build_OneWholeNumber_AlsoSearchesTheDocumentNumber(string userQuery)
  {
    SolrMainQuery main = SolrMainQuery.Build(userQuery);

    Assert.Equal(userQuery, main.Query);
    Assert.Contains(new KeyValuePair<string, string>("qf", TextFields + " doc_number"), main.Parameters);
  }

  [Theory]
  [InlineData("0")]
  [InlineData("-5")]
  [InlineData("+5")]
  [InlineData("1.5")]
  [InlineData("10423 invoice")]
  [InlineData("9223372036854775808")]
  [InlineData("abc")]
  public void Build_OtherQuery_DoesNotSearchTheDocumentNumber(string userQuery)
  {
    SolrMainQuery main = SolrMainQuery.Build(userQuery);

    Assert.Contains(new KeyValuePair<string, string>("qf", TextFields), main.Parameters);
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("   ")]
  public void Build_BlankQuery_MatchesAllWithoutEdismax(string? userQuery)
  {
    SolrMainQuery main = SolrMainQuery.Build(userQuery);

    Assert.Equal("*:*", main.Query);
    Assert.Empty(main.Parameters);
  }
}