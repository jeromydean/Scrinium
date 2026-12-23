using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;
using Scrinium.Client.Processing;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The Processing screen's "These uploads get" strip under the drop zone (POC-5): a document type and tags that every
/// file dropped or picked gets while they are set. The choice stays until cleared (✕ on each, or Clear), and the drop
/// zone shows it, so nobody uploads with a forgotten tag. "+ Add" creates tags too (decision 11).
/// </summary>
public sealed partial class UploadChoiceViewModel : ObservableObject
{
  private readonly MetadataLists _lists;

  /// <summary>Creates an empty strip.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public UploadChoiceViewModel(IScriniumApiClient apiClient, MetadataLists lists)
  {
    ArgumentNullException.ThrowIfNull(apiClient);
    ArgumentNullException.ThrowIfNull(lists);
    _lists = lists;
    TagPicker = new TagPickerViewModel(apiClient, AddTagAsync, () => _lists.LoadAsync());
    Tags.CollectionChanged += (_, _) => NotifyChoice();
    _lists.Changed += (_, _) =>
    {
      OnPropertyChanged(nameof(IsTypePickerEnabled));
      OnPropertyChanged(nameof(TypePickerTooltip));
    };
  }

  /// <summary>The "what changes" notice shown before an Access tag joins the strip (POC-5b).</summary>
  public AccessTagNoticeViewModel Notice { get; } = new();

  /// <summary>The type uploads get, or <c>null</c> for none.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasDocumentType), nameof(TypeButtonText))]
  public partial DocumentTypeChoice? DocumentType { get; private set; }

  /// <summary><c>true</c> when a type is chosen.</summary>
  public bool HasDocumentType => DocumentType is not null;

  /// <summary>The type button's text: the chosen type, or "Choose a type".</summary>
  public string TypeButtonText => DocumentType?.Name ?? "Choose a type";

  /// <summary>The tags uploads get, by name.</summary>
  public ObservableCollection<PropertyTagItem> Tags { get; } = [];

  /// <summary><c>true</c> when a type or a tag is chosen.</summary>
  public bool HasChoice => DocumentType is not null || Tags.Count > 0;

  /// <summary>The drop zone's reminder, e.g. "Uploads get: Invoice · Finance, Urgent"; empty without a choice.</summary>
  public string Summary => HasChoice ? "Uploads get: " + Given.Text : string.Empty;

  /// <summary>What the API is sent with each upload.</summary>
  public UploadChoice Choice => new(DocumentType?.Id, Tags.Select(t => t.Id).ToList());

  /// <summary>What each upload's row and timeline show.</summary>
  public UploadGiven Given => new(DocumentType?.Name, Tags.Select(t => t.Chip).ToList());

  /// <summary>The type picker's entries: "No type" and the active types.</summary>
  public ObservableCollection<DocumentTypeChoice> TypeChoices { get; } = [];

  /// <summary><c>true</c> while the type picker is open.</summary>
  [ObservableProperty]
  public partial bool IsTypePickerOpen { get; set; }

  /// <summary>Whether the type picker can open: there are active types.</summary>
  public bool IsTypePickerEnabled => _lists.ActiveDocumentTypes.Count > 0;

  /// <summary>The type picker's tooltip: why it is disabled, or what it does.</summary>
  public string TypePickerTooltip => IsTypePickerEnabled ? "Choose the type new uploads get" : DocumentPropertiesViewModel.NoTypesReason;

  /// <summary>"+ Add"'s list (people may create tags here: decision 11).</summary>
  public TagPickerViewModel TagPicker { get; }

  /// <summary><c>true</c> while "+ Add"'s list is open.</summary>
  [ObservableProperty]
  public partial bool IsTagPickerOpen { get; set; }

  /// <summary>Opens the type picker with the current list.</summary>
  [RelayCommand]
  private async Task OpenTypePickerAsync()
  {
    await _lists.RefreshAsync();
    TypeChoices.Clear();
    TypeChoices.Add(DocumentTypeChoice.None);
    foreach (DocumentTypeSummary type in _lists.ActiveDocumentTypes)
    {
      TypeChoices.Add(new DocumentTypeChoice(type.Id, type.Name));
    }

    IsTypePickerOpen = IsTypePickerEnabled;
  }

  /// <summary>Chooses the type ("No type" clears it).</summary>
  [RelayCommand]
  private void ChooseType(DocumentTypeChoice? choice)
  {
    IsTypePickerOpen = false;
    if (choice is not null)
    {
      DocumentType = choice.Id is null ? null : choice;
      NotifyChoice();
    }
  }

  /// <summary>The ✕ on the type: no type.</summary>
  [RelayCommand]
  private void ClearType()
  {
    DocumentType = null;
    NotifyChoice();
  }

  /// <summary>Opens "+ Add" with the active tags not chosen yet.</summary>
  [RelayCommand]
  private async Task OpenTagPickerAsync()
  {
    await _lists.RefreshAsync();
    TagPicker.Reset(_lists.ActiveTags.Where(t => Tags.All(c => c.Id != t.Id)), _lists.Tags.Concat(Tags.Select(c => new TagSummary(c.Id, c.Name, c.Swatch.Name, null, false))), canCreate: true);
    IsTagPickerOpen = true;
  }

  /// <summary>The ✕ on a tag chip.</summary>
  [RelayCommand]
  private void RemoveTag(PropertyTagItem? tag)
  {
    if (tag is not null)
    {
      Tags.Remove(tag);
    }
  }

  /// <summary>Clear: no type and no tags.</summary>
  [RelayCommand]
  private void Clear()
  {
    DocumentType = null;
    Tags.Clear();
    NotifyChoice();
  }

  /// <summary>
  /// Returns the "what changes" lines for an Access tag at upload (POC-5b): there is no document yet, so they are
  /// the tag's grants, e.g. "Coding gets Write while this tag is on". The uploader keeps Manage, so no line is about them.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="tag"/> is null.</exception>
  public static IReadOnlyList<AccessTagEffectLine> UploadEffect(AccessTagSummary tag)
  {
    ArgumentNullException.ThrowIfNull(tag);
    return tag.Grants.Select(g => new AccessTagEffectLine("gets", AccessTagText.GrantLine(g), false, g.GroupName, g.Level, 1)).ToList();
  }

  // An Access tag first shows what it grants and waits for the user to confirm.
  private async Task AddTagAsync(TagSummary tag)
  {
    IsTagPickerOpen = false;
    if (Tags.Any(t => t.Id == tag.Id))
    {
      return;
    }

    AccessTagSummary? rule = tag.IsAccess ? _lists.FindAccessTag(tag.Id) : null;
    if (tag.IsAccess && !await Notice.AskAsync(tag.Name, add: true, rule is null ? [] : UploadEffect(rule)))
    {
      return;
    }

    if (Tags.All(t => t.Id != tag.Id))
    {
      int index = 0;
      while (index < Tags.Count && StringComparer.CurrentCultureIgnoreCase.Compare(Tags[index].Name, tag.Name) < 0)
      {
        index++;
      }

      Tags.Insert(index, new PropertyTagItem(tag.Id, tag.Name, TagPalette.Find(tag.Color), CanRemove: true, IsAccess: tag.IsAccess, AccessTip: tag.IsAccess ? AccessTagText.Tip(rule?.Grants) : null));
    }
  }

  private void NotifyChoice()
  {
    OnPropertyChanged(nameof(HasChoice));
    OnPropertyChanged(nameof(Summary));
  }
}