using Avalonia.Controls;

namespace Scrinium.Desktop.Views.Settings;

/// <summary>Settings → Tags (POC-5). Its data context is a <see cref="Client.ViewModels.TagListViewModel"/>.</summary>
public sealed partial class TagsView : UserControl
{
  public TagsView()
  {
    InitializeComponent();
  }
}