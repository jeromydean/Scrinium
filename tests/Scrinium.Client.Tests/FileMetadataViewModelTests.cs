using Scrinium.Client.Inspecting;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

public sealed class FileMetadataViewModelTests
{
  private static readonly FileMetadataRow Title = new("Lease.pdf", "Title", "Office lease", "title");
  private static readonly FileMetadataRow Tool = new("Lease.pdf", "Creator tool", "Writer", "creator_app");
  private static readonly FileMetadataRow Notes = new("Lease.pdf", "x.notes", "first\nsecond", "x.notes");

  private static FileMetadataViewModel Create(params FileMetadataRow[] rows) => new(Guid.NewGuid(), "Office lease", rows);

  [Fact]
  public void Constructor_OneFile_ShowsEveryKeyWithoutTheFileColumn()
  {
    FileMetadataViewModel metadata = Create(Title, Tool, Notes);

    Assert.Equal("File metadata · Office lease", metadata.WindowTitle);
    Assert.False(metadata.HasSeveralFiles);
    Assert.Equal("3 keys", metadata.CountText);
    Assert.False(metadata.HasSelection);
  }

  [Theory]
  [InlineData("CREATOR", "Creator tool")]
  [InlineData("creator_app", "Creator tool")]
  [InlineData(" office ", "Title")]
  public void FindText_NameKeyOrValue_MatchesIgnoringCaseAndCounts(string find, string expected)
  {
    FileMetadataViewModel metadata = Create(Title, Tool, Notes);

    metadata.FindText = find;

    Assert.Equal([expected], metadata.Rows.Where(metadata.Matches).Select(r => r.Name));
    Assert.Equal("1 of 3 keys", metadata.CountText);
  }

  [Fact]
  public void FindText_NoMatchThenCleared_SaysSoThenShowsAll()
  {
    FileMetadataViewModel metadata = Create(Title);

    metadata.FindText = "nothing like this";
    Assert.Equal(FileMetadataViewModel.NoMatchText, metadata.CountText);

    metadata.FindText = "  ";
    Assert.Equal("1 key", metadata.CountText);
  }

  [Fact]
  public void FindText_FileName_MatchesOnlyWithSeveralFiles()
  {
    FileMetadataViewModel one = Create(Title);
    FileMetadataViewModel two = Create(Title, Tool with { FileName = "Annex.pdf" });

    one.FindText = "Lease.pdf";
    two.FindText = "annex";

    Assert.Equal(0, one.MatchCount);
    Assert.True(two.HasSeveralFiles);
    Assert.Equal("1 of 2 keys", two.CountText);
  }

  [Fact]
  public void CopyText_Rows_OneLineEachWithNameTabAndValue()
  {
    Assert.Equal("Title\tOffice lease" + Environment.NewLine + "x.notes\tfirst second", FileMetadataViewModel.CopyText([Title, Notes]));
    Assert.Equal(string.Empty, FileMetadataViewModel.CopyText([]));
  }
}