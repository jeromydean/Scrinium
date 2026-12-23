using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.Views.Documents;

/// <summary>
/// A document tab's inspector (UI-14); its data context is the document's <see cref="InspectorViewModel"/>.
/// The code-behind only puts the page text on the clipboard.
/// </summary>
public sealed partial class InspectorPanel : UserControl
{
  public InspectorPanel()
  {
    InitializeComponent();
    CopyPageTextButton.Click += OnCopyClick;
  }

  /// <summary>Puts the current page's text on the clipboard (the Copy button).</summary>
  public async Task CopyPageTextAsync()
  {
    if (DataContext is InspectorViewModel { HasPageText: true } inspector
      && TopLevel.GetTopLevel(this)?.Clipboard is IClipboard clipboard)
    {
      await clipboard.SetTextAsync(inspector.PageText);
    }
  }

  private async void OnCopyClick(object? sender, RoutedEventArgs e)
  {
    await CopyPageTextAsync();
  }
}