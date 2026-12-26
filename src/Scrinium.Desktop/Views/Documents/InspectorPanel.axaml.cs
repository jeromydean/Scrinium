using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.Views.Documents;

/// <summary>
/// A document tab's inspector (UI-14); its data context is the document's <see cref="InspectorViewModel"/>.
/// The code-behind puts the page text or a barcode's value on the clipboard, focuses the title box when editing starts and saves the
/// title when the box loses focus (POC-5).
/// </summary>
public sealed partial class InspectorPanel : UserControl
{
  private DocumentPropertiesViewModel? _properties;

  public InspectorPanel()
  {
    InitializeComponent();
    CopyPageTextButton.Click += OnCopyClick;
    InspectorTitleBox.LostFocus += OnTitleBoxLostFocus;
    DataContextChanged += (_, _) => WatchProperties((DataContext as InspectorViewModel)?.Properties);
  }

  private void WatchProperties(DocumentPropertiesViewModel? properties)
  {
    if (_properties is not null)
    {
      _properties.PropertyChanged -= OnPropertiesChanged;
    }

    _properties = properties;
    if (_properties is not null)
    {
      _properties.PropertyChanged += OnPropertiesChanged;
    }
  }

  // Editing starts: the box takes the focus with its text selected, so typing replaces it.
  private void OnPropertiesChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
  {
    if (e.PropertyName == nameof(DocumentPropertiesViewModel.IsEditingTitle) && _properties is { IsEditingTitle: true })
    {
      Avalonia.Threading.Dispatcher.UIThread.Post(() =>
      {
        InspectorTitleBox.Focus();
        InspectorTitleBox.SelectAll();
      });
    }
  }

  // Leaving the box saves, as Enter does (decision 6); the conflict notice's buttons don't count as leaving.
  private void OnTitleBoxLostFocus(object? sender, RoutedEventArgs e)
  {
    if (_properties is { IsEditingTitle: true, HasConflict: false })
    {
      _properties.CommitTitleCommand.Execute(null);
    }
  }

  /// <summary>Puts the current page's text on the clipboard (the Copy button), which then says "Copied" (UI-37).</summary>
  public async Task CopyPageTextAsync()
  {
    if (DataContext is InspectorViewModel { HasPageText: true } inspector
      && TopLevel.GetTopLevel(this)?.Clipboard is IClipboard clipboard)
    {
      Guid? sheetId = inspector.CurrentSheetId;
      string previousName = inspector.CopyAccessibleName;
      await clipboard.SetTextAsync(inspector.PageText);
      inspector.MarkPageTextCopied(sheetId);
      if (inspector.IsPageTextCopied)
      {
        AnnounceName(CopyPageTextButton, previousName, inspector.CopyAccessibleName);
      }
    }
  }

  // Puts a barcode's value on the clipboard; its button then says "Copied" (ING-8).
  private async void OnCopyBarcodeClick(object? sender, RoutedEventArgs e)
  {
    if (sender is Button { DataContext: PageBarcodeItem barcode } button
      && TopLevel.GetTopLevel(this)?.Clipboard is IClipboard clipboard)
    {
      string previousName = barcode.CopyAccessibleName;
      await clipboard.SetTextAsync(barcode.Value);
      barcode.MarkCopied();
      AnnounceName(button, previousName, barcode.CopyAccessibleName);
    }
  }

  // Avalonia raises nothing when only the accessible name changes; without this, the live setting has no effect.
  private static void AnnounceName(Button button, string previousName, string name) =>
    ControlAutomationPeer.FromElement(button)?.RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, previousName, name);

  private async void OnCopyClick(object? sender, RoutedEventArgs e)
  {
    await CopyPageTextAsync();
  }
}