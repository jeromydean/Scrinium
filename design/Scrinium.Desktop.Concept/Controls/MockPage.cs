using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Scrinium.Desktop.Concept.Controls;

/// <summary>Draws a synthetic document page (no real content) for the mock-ups.</summary>
public sealed class MockPage : Control
{
  /// <summary>The kind of page.</summary>
  public static readonly StyledProperty<PageKind> KindProperty =
    AvaloniaProperty.Register<MockPage, PageKind>(nameof(Kind));

  /// <summary>Seeds the line lengths, so each page looks different but stable.</summary>
  public static readonly StyledProperty<int> SeedProperty =
    AvaloniaProperty.Register<MockPage, int>(nameof(Seed), 1);

  /// <summary>How many search hits to highlight on the page.</summary>
  public static readonly StyledProperty<int> HitsProperty =
    AvaloniaProperty.Register<MockPage, int>(nameof(Hits));

  /// <summary>Draws a focus ring for the hit that is current.</summary>
  public static readonly StyledProperty<bool> CurrentHitProperty =
    AvaloniaProperty.Register<MockPage, bool>(nameof(CurrentHit));

  private static readonly IBrush Paper = new SolidColorBrush(Color.Parse("#FFFFFF"));
  private static readonly IBrush ScanPaper = new SolidColorBrush(Color.Parse("#F3F0E8"));
  private static readonly IBrush Ink = new SolidColorBrush(Color.Parse("#C5CBD4"));
  private static readonly IBrush DarkInk = new SolidColorBrush(Color.Parse("#7D8694"));
  private static readonly IBrush ScanInk = new SolidColorBrush(Color.Parse("#B9B4AA"));
  private static readonly IBrush Hit = new SolidColorBrush(Color.Parse("#FFD84D"));
  private static readonly IBrush Shade = new SolidColorBrush(Color.Parse("#EEF1F5"));
  private static readonly IBrush Brand = new SolidColorBrush(Color.Parse("#9AA9D6"));
  private static readonly IPen Edge = new Pen(new SolidColorBrush(Color.Parse("#22000000")), 1);
  private static readonly IPen Rule = new Pen(new SolidColorBrush(Color.Parse("#D9DEE5")), 1);
  private static readonly IPen FocusRing = new Pen(new SolidColorBrush(Color.Parse("#E8590C")), 2);

  static MockPage()
  {
    AffectsRender<MockPage>(KindProperty, SeedProperty, HitsProperty, CurrentHitProperty);
  }

  /// <summary>The kind of page.</summary>
  public PageKind Kind
  {
    get => GetValue(KindProperty);
    set => SetValue(KindProperty, value);
  }

  /// <summary>Seeds the line lengths.</summary>
  public int Seed
  {
    get => GetValue(SeedProperty);
    set => SetValue(SeedProperty, value);
  }

  /// <summary>How many search hits to highlight.</summary>
  public int Hits
  {
    get => GetValue(HitsProperty);
    set => SetValue(HitsProperty, value);
  }

  /// <summary>Draws a focus ring around the first hit.</summary>
  public bool CurrentHit
  {
    get => GetValue(CurrentHitProperty);
    set => SetValue(CurrentHitProperty, value);
  }

  /// <inheritdoc />
  public override void Render(DrawingContext context)
  {
    Rect page = new(Bounds.Size);
    if (page.Width < 4 || page.Height < 4)
    {
      return;
    }

    bool scan = Kind == PageKind.Scan;
    context.DrawRectangle(scan ? ScanPaper : Paper, Edge, page);
    Random random = new(Seed * 7919);
    double margin = page.Width * 0.09;
    double width = page.Width - margin * 2;
    double line = Math.Max(1.2, page.Height * 0.0075);
    double gap = line * 2.3;
    double y = page.Height * 0.07;
    IBrush ink = scan ? ScanInk : Ink;

    Matrix skew = scan ? Matrix.CreateRotation(-0.012) * Matrix.CreateTranslation(page.Width * 0.01, page.Height * 0.004) : Matrix.Identity;
    using (context.PushTransform(skew))
    {
      // Letterhead: a mark and two short lines.
      context.DrawRectangle(scan ? ScanInk : Brand, null, new Rect(margin, y, width * 0.08, width * 0.08), 2, 2);
      context.DrawRectangle(scan ? ScanInk : DarkInk, null, new Rect(margin + width * 0.11, y + line * 0.2, width * 0.34, line * 1.4));
      context.DrawRectangle(ink, null, new Rect(margin + width * 0.11, y + line * 2.6, width * 0.22, line));
      context.DrawRectangle(ink, null, new Rect(margin + width * 0.7, y + line * 0.2, width * 0.3, line));
      context.DrawRectangle(ink, null, new Rect(margin + width * 0.78, y + line * 2.2, width * 0.22, line));
      y += width * 0.08 + gap * 2;

      int hitsLeft = Hits;
      int lineIndex = 0;
      bool focusDrawn = false;

      void TextLine(double fraction, double indent = 0)
      {
        double w = width * fraction - indent;
        context.DrawRectangle(ink, null, new Rect(margin + indent, y, w, line), line / 2, line / 2);
        lineIndex++;
        if (hitsLeft > 0 && lineIndex % 5 == 3)
        {
          double hx = margin + indent + w * (0.15 + random.NextDouble() * 0.45);
          Rect hit = new(hx, y - line * 0.6, width * 0.16, line * 2.2);
          context.DrawRectangle(Hit, null, hit, 1, 1);
          if (CurrentHit && !focusDrawn)
          {
            context.DrawRectangle(null, FocusRing, hit.Inflate(1.5), 2, 2);
            focusDrawn = true;
          }

          hitsLeft--;
        }

        y += gap;
      }

      switch (Kind)
      {
        case PageKind.Invoice:
          context.DrawRectangle(scan ? ScanInk : DarkInk, null, new Rect(margin, y, width * 0.3, line * 2));
          y += gap * 2;
          for (int i = 0; i < 3; i++)
          {
            TextLine(0.4);
          }

          y += gap;
          context.DrawRectangle(Shade, null, new Rect(margin, y - line, width, gap * 1.4));
          y += gap * 1.6;
          for (int row = 0; row < 9; row++)
          {
            context.DrawRectangle(ink, null, new Rect(margin, y, width * (0.3 + random.NextDouble() * 0.2), line));
            context.DrawRectangle(ink, null, new Rect(margin + width * 0.66, y, width * 0.08, line));
            context.DrawRectangle(ink, null, new Rect(margin + width * 0.86, y, width * 0.14, line));
            if (hitsLeft > 0 && row % 4 == 1)
            {
              context.DrawRectangle(Hit, null, new Rect(margin - 1, y - line * 0.6, width * 0.28, line * 2.2), 1, 1);
              hitsLeft--;
            }

            y += gap;
            context.DrawLine(Rule, new Point(margin, y - gap * 0.45), new Point(margin + width, y - gap * 0.45));
          }

          y += gap;
          context.DrawRectangle(Shade, null, new Rect(margin + width * 0.55, y, width * 0.45, gap * 3.2));
          context.DrawRectangle(scan ? ScanInk : DarkInk, null, new Rect(margin + width * 0.6, y + gap, width * 0.35, line * 1.5));
          y += gap * 5;
          for (int i = 0; i < 4; i++)
          {
            TextLine(0.5 + random.NextDouble() * 0.4);
          }

          break;

        case PageKind.Form:
          for (int row = 0; row < 10 && y < page.Height * 0.9; row++)
          {
            context.DrawRectangle(ink, null, new Rect(margin, y, width * 0.2, line));
            Rect box = new(margin, y + gap * 0.7, row % 3 == 2 ? width : width * 0.47, gap * 1.6);
            context.DrawRectangle(null, Rule, box);
            if (row % 3 != 2)
            {
              context.DrawRectangle(null, Rule, new Rect(margin + width * 0.53, y + gap * 0.7, width * 0.47, gap * 1.6));
              context.DrawRectangle(ink, null, new Rect(margin + width * 0.53, y, width * 0.18, line));
            }

            y += gap * 3;
          }

          break;

        default:
          context.DrawRectangle(scan ? ScanInk : DarkInk, null, new Rect(margin, y, width * (0.45 + random.NextDouble() * 0.2), line * 1.8));
          y += gap * 2;
          while (y < page.Height * 0.9)
          {
            int lines = 3 + random.Next(4);
            for (int i = 0; i < lines && y < page.Height * 0.9; i++)
            {
              TextLine(i == lines - 1 ? 0.3 + random.NextDouble() * 0.4 : 0.92 + random.NextDouble() * 0.08);
            }

            y += gap * 0.8;
          }

          break;
      }

      // Page footer.
      context.DrawRectangle(ink, null, new Rect(margin + width * 0.45, page.Height * 0.95, width * 0.1, line));
    }
  }
}