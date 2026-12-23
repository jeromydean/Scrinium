using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Dock.Avalonia.Controls;

namespace Scrinium.Desktop.Docking;

/// <summary>
/// Marks the hot drag-guide target and its drop area (UI-19b). Dock 12.2 only fades the drop area in
/// at half opacity and leaves the target under the pointer looking like the others, so this watches
/// the opacity Dock sets on each area: a shown area is raised to full opacity and gets a 2 px accent
/// border, and it and its target get the <see cref="HotClass"/> class that the styles fill the target by.
/// The guide is drawn in Dock's own window above its owner (<c>DockSettings.UseFloatingDockAdorner</c>,
/// UI-19a), which follows its owner's theme here.
/// </summary>
public static class DockDropHighlight
{
  /// <summary>The class on the hot target's image and on its shown drop area.</summary>
  public const string HotClass = "scHot";

  /// <summary>The class of the accent border added inside each drop area.</summary>
  public const string DropAreaClass = "scDropArea";

  private static readonly string[] Sides = ["Top", "Bottom", "Left", "Right", "Center"];

  /// <summary>Watches the drop areas of every Dock drag guide whose template is applied from now on.</summary>
  public static void Register()
  {
    TemplatedControl.TemplateAppliedEvent.AddClassHandler<DockTargetBase>(OnTemplateApplied);
  }

  private static void OnTemplateApplied(DockTargetBase target, TemplateAppliedEventArgs e)
  {
    target.AttachedToVisualTree += (_, _) => FollowOwnerTheme(target);
    FollowOwnerTheme(target);
    foreach (string side in Sides)
    {
      if (e.NameScope.Find<Panel>("PART_" + side + "Indicator") is not { } area
        || area.Children.OfType<Border>().Any(b => b.Classes.Contains(DropAreaClass)))
      {
        continue;
      }

      Image? selector = e.NameScope.Find<Image>("PART_" + side + "Selector");
      Border border = new() { IsHitTestVisible = false };
      border.Classes.Add(DropAreaClass);
      area.Children.Add(border);
      area.PropertyChanged += (_, change) =>
      {
        if (change.Property == Visual.OpacityProperty)
        {
          Update(area, selector);
        }
      };
      Update(area, selector);
    }
  }

  // A window of Dock's own (the drag guide's) takes its theme from the window it is shown over. Dock
  // may give it its owner only when it shows it, so a window without one waits until it opens.
  private static void FollowOwnerTheme(DockTargetBase target)
  {
    if (TopLevel.GetTopLevel(target) is not DockAdornerWindow guideWindow)
    {
      return;
    }

    if (!BindToOwner(guideWindow))
    {
      void OnOpened(object? sender, EventArgs e)
      {
        guideWindow.Opened -= OnOpened;
        BindToOwner(guideWindow);
      }

      guideWindow.Opened += OnOpened;
    }
  }

  private static bool BindToOwner(Window guideWindow)
  {
    if (guideWindow.Owner is not Window owner)
    {
      return false;
    }

    guideWindow.Bind(TopLevel.RequestedThemeVariantProperty, owner.GetObservable(TopLevel.RequestedThemeVariantProperty));
    return true;
  }

  private static void Update(Panel area, Image? selector)
  {
    bool hot = area.Opacity > 0;
    if (hot && area.Opacity < 1)
    {
      // Dock shows the area at half opacity; the full-opacity area keeps its border at the accent's
      // own color. Setting it raises this handler again with the new value.
      area.Opacity = 1;
      return;
    }

    area.Classes.Set(HotClass, hot);
    selector?.Classes.Set(HotClass, hot);
  }
}