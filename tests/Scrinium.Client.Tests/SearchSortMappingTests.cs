using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

public class SearchSortMappingTests
{
  [Theory]
  [InlineData(SearchSortField.Relevance, false, SearchSort.Relevance)]
  [InlineData(SearchSortField.Relevance, true, SearchSort.Relevance)]
  [InlineData(SearchSortField.Uploaded, true, SearchSort.UploadedNewest)]
  [InlineData(SearchSortField.Uploaded, false, SearchSort.UploadedOldest)]
  [InlineData(SearchSortField.DocumentNumber, false, SearchSort.DocumentNumberAscending)]
  [InlineData(SearchSortField.DocumentNumber, true, SearchSort.DocumentNumberDescending)]
  [InlineData(SearchSortField.Title, false, SearchSort.TitleAscending)]
  [InlineData(SearchSortField.Title, true, SearchSort.TitleDescending)]
  [InlineData(SearchSortField.Author, false, SearchSort.AuthorAscending)]
  [InlineData(SearchSortField.Author, true, SearchSort.AuthorDescending)]
  [InlineData(SearchSortField.Pages, false, SearchSort.PagesAscending)]
  [InlineData(SearchSortField.Pages, true, SearchSort.PagesDescending)]
  [InlineData(SearchSortField.FileType, false, SearchSort.FileTypeAscending)]
  [InlineData(SearchSortField.FileType, true, SearchSort.FileTypeDescending)]
  public void ToSort_FieldAndDirection_ReturnsTheApiOrder(SearchSortField field, bool descending, SearchSort expected)
  {
    Assert.Equal(expected, SearchSortMapping.ToSort(field, descending));
  }

  [Fact]
  public void ToSort_UnknownField_ThrowsArgumentOutOfRangeException()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => SearchSortMapping.ToSort((SearchSortField)99, false));
  }

  [Theory]
  [InlineData(SearchSortField.Relevance, false, "Sorted by relevance")]
  [InlineData(SearchSortField.Title, false, "Sorted by Title, A to Z")]
  [InlineData(SearchSortField.Title, true, "Sorted by Title, Z to A")]
  [InlineData(SearchSortField.Pages, true, "Sorted by Sheets, most first")]
  [InlineData(SearchSortField.Pages, false, "Sorted by Sheets, fewest first")]
  [InlineData(SearchSortField.Uploaded, true, "Sorted by Uploaded, newest first")]
  [InlineData(SearchSortField.DocumentNumber, false, "Sorted by Document number, low first")]
  [InlineData(SearchSortField.FileType, true, "Sorted by File type, Z to A")]
  public void Describe_FieldAndDirection_NamesBoth(SearchSortField field, bool descending, string expected)
  {
    Assert.Equal(expected, SearchSortMapping.Describe(field, descending));
  }

  [Fact]
  public void All_Options_ListEveryFieldOnceWithTheirDefaultDirections()
  {
    Assert.Equal(Enum.GetValues<SearchSortField>(), SearchSortFieldOption.All.Select(o => o.Field));
    Assert.Equal(
      [SearchSortField.Uploaded, SearchSortField.Pages, SearchSortField.DocumentDate],
      SearchSortFieldOption.All.Where(o => o.DefaultDescending).Select(o => o.Field));
    Assert.Equal("Relevance", SearchSortFieldOption.All[0].ToString());
  }
}