using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Moq;
using Scrinium.Client;
using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views;
using Scrinium.Desktop.Views.Documents;

namespace Scrinium.Desktop.Tests;

// UI-42: the file metadata window, opened from the inspector's Details and driven with real clicks and keys.
public sealed partial class MainWindowTests
{
  [AvaloniaFact]
  public async Task FileMetadataWindow_Opened_ShowsTheKeysInTheGridInLightAndDark()
  {
    await WithFileMetadataAsync((_, _, dialog) =>
    {
      Assert.Equal("File metadata · Lease agreement", dialog.Title);
      Assert.True(dialog.CanResize);
      Assert.Equal(["Title", "Author", "custom.key0"], GridNames(dialog).Take(3));
      Assert.False(Named<DataGrid>(dialog, "MetadataGrid").Columns[0].IsVisible);
      Click(dialog, Cell(dialog, "Example Author"));
      Assert.Equal("Example Author", Named<SelectableTextBlock>(dialog, "SelectedMetadataValue").Text);

      dialog.RequestedThemeVariant = ThemeVariant.Light;
      Dispatcher.UIThread.RunJobs();
      string light = ViewCapture.SavePng(dialog, "file-metadata-light");
      dialog.RequestedThemeVariant = ThemeVariant.Dark;
      Dispatcher.UIThread.RunJobs();
      string dark = ViewCapture.SavePng(dialog, "file-metadata-dark");
      Assert.All([light, dark], path => Assert.True(new FileInfo(path).Length > 0));
      return Task.CompletedTask;
    });
  }

  [AvaloniaFact]
  public async Task FileMetadataWindow_HeaderClicked_SortsAndFindKeepsTheOrder()
  {
    await WithFileMetadataAsync((_, _, dialog) =>
    {
      DataGridColumnHeader name = dialog.GetVisualDescendants().OfType<DataGridColumnHeader>().Single(h => Equals(h.Content, "Name"));
      Click(dialog, name);
      Assert.Equal(["Author", "custom.key0"], GridNames(dialog).Take(2));
      Click(dialog, name);
      Assert.Equal(["Title", "custom.key5"], GridNames(dialog).Take(2));
      Click(dialog, Cell(dialog, "Example Author"));

      Click(dialog, Named<TextBox>(dialog, "MetadataFindBox"));
      dialog.KeyTextInput("CUSTOM");
      Dispatcher.UIThread.RunJobs();

      Assert.False(Named<Button>(dialog, "CopyMetadataButton").IsEnabled);
      Assert.Equal("6 of 8 keys", Named<TextBlock>(dialog, "MetadataCountText").Text);
      Assert.Equal(["custom.key5", "custom.key4", "custom.key3", "custom.key2", "custom.key1", "custom.key0"], GridNames(dialog));
      return Task.CompletedTask;
    });
  }

  [AvaloniaTheory]
  [InlineData(true)]
  [InlineData(false)]
  public async Task FileMetadataWindow_Copy_PutsTheSelectedRowsOnTheClipboardInGridOrder(bool withKeys)
  {
    await WithFileMetadataAsync(async (_, _, dialog) =>
    {
      IClipboard clipboard = dialog.Clipboard ?? throw new InvalidOperationException("The headless window has no clipboard.");
      Assert.False(Named<Button>(dialog, "CopyMetadataButton").IsEnabled);
      Click(dialog, Cell(dialog, "Example Author"));
      Click(dialog, Cell(dialog, "Lease agreement"), RawInputModifiers.Control);

      if (withKeys)
      {
        dialog.KeyPress(Key.C, RawInputModifiers.Control, PhysicalKey.C, "c");
      }
      else
      {
        Click(dialog, Named<Button>(dialog, "CopyMetadataButton"));
      }

      Dispatcher.UIThread.RunJobs();
      Assert.Equal("Title\tLease agreement" + Environment.NewLine + "Author\tExample Author", await clipboard.TryGetTextAsync());
    });
  }

  [AvaloniaTheory]
  [InlineData(true)]
  [InlineData(false)]
  public async Task FileMetadataWindow_Escape_ClosesItFromTheGridAndTheFindBox(bool inGrid)
  {
    await WithFileMetadataAsync((window, _, dialog) =>
    {
      Click(dialog, inGrid ? Cell(dialog, "Example Author") : Named<TextBox>(dialog, "MetadataFindBox"));

      dialog.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
      Dispatcher.UIThread.RunJobs();

      Assert.Empty(window.OwnedWindows);
      return Task.CompletedTask;
    });
  }

  [AvaloniaFact]
  public async Task FileMetadataWindow_OpenedAgain_ReusesItAndSigningOutClosesIt()
  {
    await WithFileMetadataAsync(async (window, viewModel, dialog) =>
    {
      Click(window, Find<Button>(window, "ShowAllMetadataButton"));
      Assert.Same(dialog, Assert.Single(window.OwnedWindows));

      viewModel.Documents.CloseActive();
      Dispatcher.UIThread.RunJobs();
      Assert.Same(dialog, Assert.Single(window.OwnedWindows));

      await viewModel.SignOutCommand.ExecuteAsync(null);
      await WaitForAsync(() => window.OwnedWindows.Count == 0);
    });
  }

  [AvaloniaFact]
  public async Task FileMetadataWindow_FromAFloatingDocument_BelongsToTheMainWindow()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerInspector(apiClient);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenWithInspectorAsync(window, viewModel, bundleId);
      InspectorViewModel inspector = Active(viewModel).Inspector;
      window.DockFactory?.FloatDockable(TabOf(window, viewModel.Documents.Documents[0]));
      Window floating = await FloatingWindowAsync(window);

      FileMetadataWindow? dialog = FileMetadataWindow.Open(floating, inspector);

      Assert.NotNull(dialog);
      Assert.Same(window, dialog.Owner);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task InspectorDetails_VeryLongValue_TakesAtMostThreeLines()
  {
    Mock<IScriniumApiClient> apiClient = new();
    string value = string.Join(' ', Enumerable.Repeat("synthetic words", 200));
    (Guid bundleId, _) = AnswerInspector(apiClient, longValue: value);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenWithInspectorAsync(window, viewModel, bundleId);
      List<SelectableTextBlock> values = Find<ItemsControl>(window, "MetadataRowsList").GetVisualDescendants().OfType<SelectableTextBlock>().ToList();
      double oneLine = values.Single(v => v.Text == "Lease agreement").Bounds.Height;

      Assert.InRange(values.Single(v => v.Text == value).Bounds.Height, oneLine * 2, (oneLine * 3) + 2);
      Assert.Equal("Open file metadata", Find<Button>(window, "ShowAllMetadataButton").Content);
      ViewCapture.SavePng(window, "inspector-long-metadata");
    }
    finally
    {
      window.Close();
    }
  }

  private static async Task WithFileMetadataAsync(Func<MainWindow, MainWindowViewModel, FileMetadataWindow, Task> test)
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerInspector(apiClient, metadataKeys: 8);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenWithInspectorAsync(window, viewModel, bundleId);
      Click(window, Find<Button>(window, "ShowAllMetadataButton"));
      FileMetadataWindow dialog = Assert.IsType<FileMetadataWindow>(Assert.Single(window.OwnedWindows));
      Dispatcher.UIThread.RunJobs();
      await test(window, viewModel, dialog);
    }
    finally
    {
      window.Close();
    }
  }

  // The Name column's texts from top to bottom.
  private static List<string?> GridNames(Window dialog)
  {
    Dispatcher.UIThread.RunJobs();
    return Named<DataGrid>(dialog, "MetadataGrid").GetVisualDescendants().OfType<DataGridRow>()
      .Where(r => r.IsVisible)
      .OrderBy(r => r.Bounds.Y)
      .Select(r => (r.DataContext as Scrinium.Client.Inspecting.FileMetadataRow)?.Name)
      .ToList();
  }

  private static TextBlock Cell(Window dialog, string text)
  {
    Dispatcher.UIThread.RunJobs();
    return Named<DataGrid>(dialog, "MetadataGrid").GetVisualDescendants().OfType<DataGridCell>()
      .SelectMany(c => c.GetVisualDescendants().OfType<TextBlock>()).First(t => t.Text == text);
  }
}