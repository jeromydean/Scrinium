using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dock.Avalonia.Controls;
using Material.Icons;
using Moq;
using Scrinium.Client;
using Scrinium.Client.Api;
using Scrinium.Client.Planned;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views;
using Scrinium.Desktop.Views.Documents;

namespace Scrinium.Desktop.Tests;

// UI-14: the document tab's inspector (Details, Text, Access), the preview's Details tab and tab titles.
public sealed partial class MainWindowTests
{
  private const string LeaseText = "This lease is made between the parties named below.";

  [AvaloniaFact]
  public async Task DetailsToggle_Clicked_OpensAndClosesTheInspector()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerInspector(apiClient);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundleId);
      Assert.False(IsShown(window, "ViewerPanel") && Active(viewModel).DetailsPanel.IsOpen);

      Click(window, Find<ToggleButton>(window, "DetailsPanelButton"));
      await WaitForAsync(() => IsShown(window, "Inspector") && Find<TextBlock>(window, "InspectorTitleText").Text == "Lease agreement");

      Assert.True(Active(viewModel).DetailsPanel.IsFlyout);
      Assert.Equal(DocumentTabView.InspectorWidth, Find<InspectorPanel>(window, "Inspector").Bounds.Width, 1);
      Assert.Equal("Text: 1 sheet text layer, 1 OCR", Find<TextBlock>(window, "InspectorStatusText").Text);

      Click(window, Find<ToggleButton>(window, "DetailsPanelButton"));
      Assert.False(Active(viewModel).DetailsPanel.IsOpen);
      Assert.False(IsShown(window, "Inspector"));
    }
    finally
    {
      window.Close();
    }
  }

  private static List<string?> ShownTextsIn(Control control) =>
    control.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();

  [AvaloniaFact]
  public async Task InspectorDetails_Open_ShowsDocumentFactsAndTheFirstFileMetadataAndOpensTheRest()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerInspector(apiClient, metadataKeys: 8);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenWithInspectorAsync(window, viewModel, bundleId);

      List<string?> facts = TextsIn(Find<ItemsControl>(window, "DocumentRowsList"));
      Assert.Equal(["Number", "10423", "File", "Lease.pdf · 2 KB", "Sheets", "2"], facts.Take(6));
      Assert.Contains("Text layer: 1 sheet · OCR: 1 sheet", facts);
      Assert.Contains(facts, f => f is not null && f.EndsWith(" by you", StringComparison.Ordinal));
      List<string?> metadata = ShownTextsIn(Find<ItemsControl>(window, "MetadataRowsList"));
      Assert.Equal(["Title", "Lease agreement", "Author", "Example Author"], metadata.Take(4));
      Assert.Equal(12, metadata.Count);
      Button showAll = Find<Button>(window, "ShowAllMetadataButton");
      Assert.Equal("Show all 8 keys", showAll.Content);

      Click(window, showAll);

      FileMetadataWindow all = Assert.IsType<FileMetadataWindow>(Assert.Single(window.OwnedWindows));
      Assert.Equal("8 keys", Named<TextBlock>(all, "MetadataCountText").Text);
      Assert.Equal(12, ShownTextsIn(Find<ItemsControl>(window, "MetadataRowsList")).Count);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaTheory]
  [InlineData("CorrespondentSection", nameof(PlannedFeatures.Correspondent))]
  [InlineData("FieldsSection", nameof(PlannedFeatures.Fields))]
  [InlineData("RetentionSection", nameof(PlannedFeatures.Retention))]
  public async Task InspectorPlannedSection_Open_ShowsHeadingPlanTagAndDescriptionOnly(string name, string feature)
  {
    PlannedFeature expected = Feature(feature);
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerInspector(apiClient);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenWithInspectorAsync(window, viewModel, bundleId);
      PlannedSection section = Find<PlannedSection>(window, name);

      Assert.True(section.IsEffectivelyVisible);
      Assert.Equal([expected.Heading, expected.PlanIdText, expected.Description], TextsIn(section));
      Assert.Equal(expected.ToolTip, ToolTip.GetTip(section));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task InspectorTextTab_Clicked_ShowsThePagesTextAndFollowsThePage()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, Guid childId) = AnswerInspector(apiClient);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenWithInspectorAsync(window, viewModel, bundleId);

      Click(window, Find<Button>(window, "InspectorTabText"));
      await WaitForAsync(() => Find<SelectableTextBlock>(window, "PageTextBlock").Text == LeaseText);
      Assert.Equal("From the PDF's text layer", Find<TextBlock>(window, "PageTextSourceText").Text);
      Assert.True(Find<Button>(window, "CopyPageTextButton").IsEffectivelyEnabled);
      Assert.False(IsShown(window, "InspectorDetailsScroller"));

      Click(window, Find<Button>(window, "NextPageButton"));
      await WaitForAsync(() => Find<TextBlock>(window, "PageTextSourceText").Text == "From OCR");

      Assert.Equal(string.Empty, Find<SelectableTextBlock>(window, "PageTextBlock").Text);
      Assert.True(IsShown(window, "NoPageTextText"));
      Assert.False(Find<Button>(window, "CopyPageTextButton").IsEffectivelyEnabled);
      apiClient.Verify(c => c.GetSheetTextAsync(childId, It.IsAny<CancellationToken>()), Times.Once);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task InspectorTextTab_PageWithBarcodes_ListsThemAboveTheTextWithCopyButtons()
  {
    // ING-8. The second value is longer than the panel is wide.
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerInspector(apiClient);
    string address = "https://example.com/documents/" + new string('a', 120);
    apiClient.Setup(c => c.GetSheetTextAsync(bundleId, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SheetText(bundleId, LeaseText, SheetText.TextLayerSource) { Barcodes = [new("code128", "INV-2736-0042"), new("qr", address)] });
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenWithInspectorAsync(window, viewModel, bundleId);
      Click(window, Find<Button>(window, "InspectorTabText"));
      await WaitForAsync(() => IsShown(window, "PageBarcodesSection"));
      Dispatcher.UIThread.RunJobs();
      IClipboard clipboard = window.Clipboard ?? throw new InvalidOperationException("The headless window has no clipboard.");

      Control section = Find<Control>(window, "PageBarcodesSection");
      Assert.Equal(["INV-2736-0042", address], Named<SelectableTextBlock>(section, "BarcodeValueText").Select(t => t.Text));
      Assert.Equal(["Code 128", "QR code"], Named<TextBlock>(section, "BarcodeTypeText").Select(t => t.Text));
      List<Button> copies = Named<Button>(section, "CopyBarcodeButton");
      Assert.Equal(["Copy Code 128 INV-2736-0042", "Copy QR code " + address], copies.Select(AutomationProperties.GetName));
      Assert.All(copies, c => Assert.True(Right(c, window) <= Right(section, window) + 0.5, "The copy button is cut off."));
      Assert.True(Top(section, window) < Top(Find<Control>(window, "PageTextBlock"), window));
      ViewCapture.SavePng(window, "inspector-barcodes");

      Click(window, copies[0]);
      await WaitForAsync(() => copies[0].Content as string == "Copied");
      Assert.Equal("INV-2736-0042", await clipboard.TryGetTextAsync());
      Assert.Equal("Barcode copied", AutomationProperties.GetName(copies[0]));
      Assert.Equal(MaterialIconKind.Check, ButtonIcon.GetKind(copies[0]));
      Assert.Equal("Copy", copies[1].Content);

      Click(window, Find<Button>(window, "NextPageButton"));
      await WaitForAsync(() => Find<TextBlock>(window, "PageTextSourceText").Text == "From OCR");
      Assert.False(IsShown(window, "PageBarcodesSection"));
    }
    finally
    {
      window.Close();
    }

    static List<T> Named<T>(Control root, string name) where T : Control => root.GetVisualDescendants().OfType<T>().Where(c => c.Name == name).ToList();
    static double Top(Control control, Visual root) => control.TranslatePoint(default, root)?.Y ?? double.NaN;
    static double Right(Control control, Visual root) => control.TranslatePoint(new Point(control.Bounds.Width, 0), root)?.X ?? double.NaN;
  }

  [AvaloniaFact]
  public async Task InspectorCopyButton_Clicked_PutsThePageTextOnTheClipboardAndSaysCopied()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerInspector(apiClient);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenWithInspectorAsync(window, viewModel, bundleId);
      Click(window, Find<Button>(window, "InspectorTabText"));
      await WaitForAsync(() => Find<SelectableTextBlock>(window, "PageTextBlock").Text == LeaseText);
      IClipboard clipboard = window.Clipboard ?? throw new InvalidOperationException("The headless window has no clipboard.");
      await clipboard.SetTextAsync("something else");

      Button copy = Find<Button>(window, "CopyPageTextButton");
      double width = copy.Bounds.Width;
      Assert.Equal("Copy", copy.Content);
      Assert.Equal(MaterialIconKind.ContentCopy, ButtonIcon.GetKind(copy));
      List<object?> announcedNames = [];
      ControlAutomationPeer.CreatePeerForElement(copy).PropertyChanged += (_, e) =>
      {
        if (e.Property == AutomationElementIdentifiers.NameProperty)
        {
          announcedNames.Add(e.NewValue);
        }
      };

      Click(window, copy);
      await WaitForAsync(() => copy.Content as string == "Copied");
      Dispatcher.UIThread.RunJobs();

      Assert.Equal(width, copy.Bounds.Width, 1);
      Assert.Equal(MaterialIconKind.Check, ButtonIcon.GetKind(copy));
      Assert.Equal("Sheet text copied", AutomationProperties.GetName(copy));
      Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(copy));
      Assert.Equal("Sheet text copied", Assert.Single(announcedNames));
      Assert.Equal(LeaseText, await clipboard.TryGetTextAsync());
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task InspectorAccessTab_Clicked_ShowsTheSummarySentenceOnly()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerInspector(apiClient);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenWithInspectorAsync(window, viewModel, bundleId);

      Click(window, Find<Button>(window, "InspectorTabAccess"));

      Assert.True(IsShown(window, "InspectorAccessPanel"));
      Assert.Equal("Shared with 1 person, 1 group and 2 roles", Find<TextBlock>(window, "AccessSentenceText").Text);
      Assert.Contains("selected", Find<Button>(window, "InspectorTabAccess").Classes);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task DocumentTab_FactsArrive_TitleIsNumberAndFileTitleWithTheFullTitleAsTooltip()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerInspector(apiClient);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundleId);
      await WaitForAsync(() => Active(viewModel).Title == "10423 · Lease agreement");

      DocumentTabStripItem tab = window.GetVisualDescendants().OfType<DocumentTabStripItem>()
        .Single(t => TextsIn(t).Contains("10423 · Lease agreement"));
      Assert.Equal("Lease agreement", ToolTip.GetTip(tab));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task PreviewDetailsTab_Clicked_ShowsTheBundlesFactsInsteadOfThePage()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerInspector(apiClient);
    SearchHit hit = FactsHit(10423, 1, "Lease.pdf", null) with { BundleId = bundleId, SheetId = bundleId };
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      AnswerSearchWith(apiClient, hit);
      await viewModel.Search.SearchCommand.ExecuteAsync(null);
      viewModel.Search.SelectedResult = viewModel.Search.Results[0];
      await WaitForAsync(() => viewModel.Search.Preview.IsOpen && !viewModel.Search.Preview.IsLoading);

      Click(window, Find<Button>(window, "PreviewTabDetails"));
      await WaitForAsync(() => IsShown(window, "PreviewDetailsPanel") && TextsIn(Find<Control>(window, "PreviewDetails")).Contains("Lease agreement"));

      Assert.False(IsShown(window, "PreviewPagePanel"));
      Assert.Contains("selected", Find<Button>(window, "PreviewTabDetails").Classes);
      Assert.Contains("10423", TextsIn(Find<Control>(window, "PreviewDetails")));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task DocumentTab_InspectorOpen_SavesLightAndDarkScreenshots()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerInspector(apiClient, metadataKeys: 8);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenWithInspectorAsync(window, viewModel, bundleId);

      string light = ViewCapture.SavePng(window, "document-tab-inspector-light");
      window.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
      Dispatcher.UIThread.RunJobs();
      string dark = ViewCapture.SavePng(window, "document-tab-inspector-dark");

      Assert.All([light, dark], path => Assert.True(new FileInfo(path).Length > 0));
    }
    finally
    {
      window.Close();
    }
  }

  // Docked (UI-38), so the tests can use the page and the inspector in turn; MainWindowTests.Panels.cs covers the flyout.
  private static async Task OpenWithInspectorAsync(MainWindow window, MainWindowViewModel viewModel, Guid bundleId)
  {
    await OpenDocumentAsync(window, viewModel, bundleId);
    Active(viewModel).DetailsPanel.TogglePin();
    await WaitForAsync(() => IsShown(window, "Inspector") && Find<TextBlock>(window, "InspectorTitleText").Text == "Lease agreement");
  }

  // The two-page bundle of AnswerViewer with its facts, metadata and page texts: page 1 from the text layer, page 2 an OCR page without text.
  private static (Guid BundleId, Guid ChildId) AnswerInspector(Mock<IScriniumApiClient> apiClient, int metadataKeys = 2, string? longValue = null)
  {
    (Guid bundleId, Guid childId) = AnswerViewer(apiClient, 10423);
    apiClient.Setup(c => c.GetBundleDetailsAsync(bundleId, It.IsAny<CancellationToken>())).ReturnsAsync(new BundleDetails(
      bundleId, 10423, "Lease agreement", "Lease agreement", new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero), BundleDetails.CreatedByYou, 2,
      [new BundleFile(Guid.NewGuid(), "Lease.pdf", "application/pdf", 2048, 2)], new PageTextCounts(1, 1, 0), new AccessSummary(1, 1, 2, 0)));
    List<MetadataPair> pairs = [new("title", "Lease agreement"), new("author", "Example Author")];
    pairs.AddRange(Enumerable.Range(0, Math.Max(0, metadataKeys - 2)).Select(i => new MetadataPair("custom.key" + i, "value " + i)));
    if (longValue is not null)
    {
      pairs.Insert(2, new MetadataPair("subject", longValue));
    }

    apiClient.Setup(c => c.GetBundleMetadataAsync(bundleId, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundleMetadata(bundleId, [new FileMetadata(Guid.NewGuid(), "Lease.pdf", pairs)]));
    apiClient.Setup(c => c.GetSheetTextAsync(bundleId, It.IsAny<CancellationToken>())).ReturnsAsync(new SheetText(bundleId, LeaseText, SheetText.TextLayerSource));
    apiClient.Setup(c => c.GetSheetTextAsync(childId, It.IsAny<CancellationToken>())).ReturnsAsync(new SheetText(childId, string.Empty, SheetText.OcrSource));
    return (bundleId, childId);
  }
}