using Avalonia.Controls.Documents;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Scrinium.Client.Api;
using Scrinium.Desktop.Views;

namespace Scrinium.Desktop.Tests.Views;

public sealed class SnippetTextBlockTests
{
  [AvaloniaFact]
  public void Parts_Set_BecomeRunsInOrderWithTheMatchStyled()
  {
    SnippetTextBlock block = new();

    block.Parts = [new SnippetPart("Total due ", false), new SnippetPart("tax", true), new SnippetPart(" in March", false)];

    Assert.NotNull(block.Inlines);
    Run[] runs = block.Inlines.OfType<Run>().ToArray();
    Assert.Equal(["Total due ", "tax", " in March"], runs.Select(r => r.Text));
    Assert.Equal(FontWeight.SemiBold, runs[1].FontWeight);
    Assert.Same(SnippetTextBlock.MatchBackground, runs[1].Background);
    Assert.NotEqual(FontWeight.SemiBold, runs[0].FontWeight);
    Assert.Null(runs[0].Background);
    Assert.Equal(3, block.Inlines.Count);
  }

  [AvaloniaFact]
  public void Parts_SetToNull_EmptiesTheText()
  {
    SnippetTextBlock block = new() { Parts = [new SnippetPart("tax", true)] };

    block.Parts = null;

    Assert.NotNull(block.Inlines);
    Assert.Empty(block.Inlines);
  }

  [AvaloniaFact]
  public void Parts_Replaced_ShowsOnlyTheNewParts()
  {
    SnippetTextBlock block = new() { Parts = [new SnippetPart("old", false)] };

    block.Parts = [new SnippetPart("new", true)];

    Assert.NotNull(block.Inlines);
    Assert.Equal(["new"], block.Inlines.OfType<Run>().Select(r => r.Text));
  }

  [AvaloniaFact]
  public void Parts_Match_HasDarkTextAndPlainPartsKeepTheThemeColor()
  {
    SnippetTextBlock block = new();

    block.Parts = [new SnippetPart("Total due ", false), new SnippetPart("tax", true)];

    Assert.NotNull(block.Inlines);
    Run[] runs = block.Inlines.OfType<Run>().ToArray();
    Assert.Same(SnippetTextBlock.MatchForeground, runs[1].Foreground);
    Assert.False(runs[0].IsSet(TextElement.ForegroundProperty));
  }
}