using Avalonia.Controls;
using Avalonia.Threading;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.Views.Search;

/// <summary>
/// The quick filter row (UI-46). Its data context is a <see cref="MainWindowViewModel"/>. The code-behind only tells the view
/// model how many buttons fit.
/// </summary>
public sealed partial class QuickFilterRow : UserControl
{
  public QuickFilterRow()
  {
    InitializeComponent();
    QuickFilterButtons.ShownCountChanged += (_, _) => UpdateShown();
  }

  protected override void OnDataContextChanged(EventArgs e)
  {
    base.OnDataContextChanged(e);
    UpdateShown();
  }

  // After the layout: the chips below the row change with it.
  private void UpdateShown() => Dispatcher.UIThread.Post(() =>
  {
    if (DataContext is MainWindowViewModel viewModel)
    {
      viewModel.Search.QuickFilters.SetShownCount(QuickFilterButtons.ShownCount);
    }
  });
}