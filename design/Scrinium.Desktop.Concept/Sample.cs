using Avalonia.Media;
using Scrinium.Desktop.Concept.Controls;

namespace Scrinium.Desktop.Concept;

/// <summary>A tag as shown on a chip.</summary>
public sealed record Tag(string Name, IBrush Color);

/// <summary>One search result row.</summary>
public sealed record ResultRow(
  string Number,
  string Title,
  string FileType,
  string Detail,
  string Before,
  string Hit,
  string After,
  string MatchPages,
  IReadOnlyList<Tag> Tags,
  PageKind Kind,
  int Seed,
  bool IsChecked,
  bool IsSelected);

/// <summary>A facet value with its count.</summary>
public sealed record FacetValue(string Label, string Count, bool IsChecked);

/// <summary>A short row in a dashboard widget.</summary>
public sealed record WidgetRow(string Number, string Title, string Meta);

/// <summary>A pipeline stage of an upload.</summary>
public sealed record Stage(string Name, string State)
{
  /// <summary>The stage finished.</summary>
  public bool IsDone => State == "done";

  /// <summary>The stage is running.</summary>
  public bool IsActive => State == "active";

  /// <summary>The stage failed.</summary>
  public bool IsFailed => State == "failed";
}

/// <summary>An upload moving through processing.</summary>
public sealed record JobRow(string FileName, string FileType, string UploadedBy, string Size, IReadOnlyList<Stage> Stages, string Started, string Status, string StatusKind, bool IsSelected)
{
  /// <summary>The upload finished.</summary>
  public bool IsDone => StatusKind == "done";

  /// <summary>The upload is being processed.</summary>
  public bool IsActive => StatusKind == "active";

  /// <summary>The upload failed.</summary>
  public bool IsFailed => StatusKind == "failed";
}

/// <summary>A tag in the admin list.</summary>
public sealed record TagAdminRow(Tag Tag, string Documents, string Grants, string Events, string Retention);

/// <summary>A thumbnail in the viewer's strip.</summary>
public sealed record ThumbRow(string Label, PageKind Kind, int Seed, int Hits, bool IsCurrent)
{
  /// <summary>Whether the page has search hits.</summary>
  public bool HasHits => Hits > 0;
}

/// <summary>Synthetic data for the mock-ups. Every name, number and company is made up.</summary>
public static class Sample
{
  private static readonly Tag Contracts = new("Contracts", Brush("#2F55C8"));
  private static readonly Tag Finance = new("Finance", Brush("#16794A"));
  private static readonly Tag Unpaid = new("Unpaid", Brush("#C42B1C"));
  private static readonly Tag Facilities = new("Facilities", Brush("#A15C00"));
  private static readonly Tag Intake = new("Intake", Brush("#7A4FC4"));
  private static readonly Tag Restricted = new("Restricted", Brush("#5D6878"));
  private static readonly Tag Legal = new("Legal hold", Brush("#B3261E"));

  /// <summary>The result list of the search screen.</summary>
  public static IReadOnlyList<ResultRow> Results { get; } =
  [
    new("10423", "Lease agreement, 14 Harbor Street", "PDF", "12 pages · Harbor St lease (3 files) · Alex Morgan · 18 Dec 2026",
      "…the tenant shall keep the premises at ", "14 Harbor Street", " in good repair and return them at the end of the term…",
      "Matches on pages 1, 3, 4 and 9", [Contracts, Facilities], PageKind.Letter, 3, true, true),
    new("10431", "Invoice INV-2207, Harbor Properties", "PDF", "2 pages · Jordan Lee · 17 Dec 2026",
      "Rent for December, unit 3B, ", "14 Harbor Street", ". Payment due within 30 days of the invoice date…",
      "Matches on page 1", [Finance, Unpaid], PageKind.Invoice, 5, true, false),
    new("10440", "Intake scan, maintenance request", "TIFF", "4 pages · OCR · Sam Patel · 16 Dec 2026",
      "…water damage reported at ", "Harbor Street", " building, second floor corridor, ceiling tiles…",
      "Matches on pages 2 and 3", [Intake, Facilities], PageKind.Scan, 8, false, false),
    new("10388", "Insurance certificate 2027", "DOCX", "3 pages · converted from DOCX · Alex Morgan · 9 Dec 2026",
      "Insured location: ", "14 Harbor Street", ", including common areas and parking, policy period…",
      "Matches on page 1", [Contracts], PageKind.Form, 11, false, false),
    new("10352", "Board minutes, November", "PDF", "18 pages · Priya Shah · 2 Dec 2026",
      "…approved the renewal of the ", "Harbor Street", " lease subject to the revised maintenance schedule…",
      "Matches on pages 6 and 7", [Restricted, Legal], PageKind.Letter, 13, false, false),
    new("10307", "Vendor quote, roof repair", "PNG", "1 page · OCR · Jordan Lee · 27 Nov 2026",
      "Site: ", "14 Harbor St", ". Replace flashing and two skylights; estimate valid for 60 days…",
      "Matches on page 1", [Facilities, Finance], PageKind.Invoice, 17, false, false),
  ];

  /// <summary>File type facet values.</summary>
  public static IReadOnlyList<FacetValue> FileTypes { get; } =
  [
    new("PDF", "812", true), new("Word (DOCX, DOC)", "214", false), new("TIFF scans", "158", false),
    new("PNG, JPEG", "71", false), new("Excel (XLSX)", "29", false),
  ];

  /// <summary>Uploaded-by facet values.</summary>
  public static IReadOnlyList<FacetValue> UploadedBy { get; } =
  [
    new("Me", "301", false), new("Jordan Lee", "254", false), new("Sam Patel", "188", false), new("Priya Shah", "97", false),
  ];

  /// <summary>Document type facet values.</summary>
  public static IReadOnlyList<FacetValue> DocumentTypes { get; } =
  [
    new("Contract", "402", true), new("Invoice", "377", false), new("Correspondence", "221", false), new("Minutes", "64", false),
  ];

  /// <summary>Tag facet values.</summary>
  public static IReadOnlyList<Tag> TagCloud { get; } = [Contracts, Finance, Facilities, Intake, Unpaid, Restricted];

  /// <summary>A saved search on the dashboard.</summary>
  public static IReadOnlyList<WidgetRow> UnpaidInvoices { get; } =
  [
    new("10431", "Invoice INV-2207, Harbor Properties", "17 Dec"),
    new("10419", "Invoice 88-1043, Northgate Supplies", "15 Dec"),
    new("10398", "Invoice 2026-311, Clearwater Cleaning", "11 Dec"),
    new("10377", "Invoice INV-2189, Harbor Properties", "6 Dec"),
    new("10360", "Invoice A-5521, Summit Elevators", "3 Dec"),
  ];

  /// <summary>Another saved search on the dashboard.</summary>
  public static IReadOnlyList<WidgetRow> Expiring { get; } =
  [
    new("10423", "Lease agreement, 14 Harbor Street", "in 38 days"),
    new("10215", "Service contract, Summit Elevators", "in 52 days"),
    new("10190", "Software licence, scheduling system", "in 71 days"),
    new("10102", "Parking agreement, Pier Lot B", "in 86 days"),
  ];

  /// <summary>Recently opened documents.</summary>
  public static IReadOnlyList<ResultRow> Recent { get; } = [Results[0], Results[2], Results[3], Results[1]];

  /// <summary>Uploads moving through processing.</summary>
  public static IReadOnlyList<JobRow> Jobs { get; } =
  [
    new("site-survey-2026-12.tiff", "TIFF", "Sam Patel", "48.2 MB",
      [new("Received", "done"), new("Inspect", "done"), new("Split", "done"), new("OCR 14/38", "active"), new("Thumbnails", "todo"), new("Index", "todo")],
      "14:06", "Reading text (OCR)", "active", true),
    new("tenant-handbook.docx", "DOCX", "Alex Morgan", "2.1 MB",
      [new("Received", "done"), new("Convert", "active"), new("Split", "todo"), new("Text", "todo"), new("Thumbnails", "todo"), new("Index", "todo")],
      "14:07", "Converting to PDF", "active", false),
    new("payroll-summary-q4.xlsx", "XLSX", "Priya Shah", "640 KB",
      [new("Received", "done"), new("Inspect", "failed"), new("Split", "todo"), new("Text", "todo"), new("Thumbnails", "todo"), new("Index", "todo")],
      "13:58", "Password-protected file", "failed", false),
    new("invoice-inv-2207.pdf", "PDF", "Jordan Lee", "312 KB",
      [new("Received", "done"), new("Inspect", "done"), new("Split", "done"), new("Text", "done"), new("Thumbnails", "done"), new("Index", "done")],
      "13:41", "Searchable", "done", false),
    new("roof-quote.png", "PNG", "Jordan Lee", "1.8 MB",
      [new("Received", "done"), new("Inspect", "done"), new("Split", "done"), new("OCR", "done"), new("Thumbnails", "done"), new("Index", "done")],
      "13:39", "Searchable", "done", false),
    new("scan-0042.pdf", "PDF", "Sam Patel", "96.0 MB",
      [new("Received", "done"), new("Inspect", "done"), new("Split", "failed"), new("Text", "todo"), new("Thumbnails", "todo"), new("Index", "todo")],
      "13:12", "Damaged PDF (retried 5 times)", "failed", false),
  ];

  /// <summary>Tags in the admin screen.</summary>
  public static IReadOnlyList<TagAdminRow> AdminTags { get; } =
  [
    new(Contracts, "2,418", "Records team, Legal", "When added", "7 years"),
    new(Finance, "5,902", "Finance", "When added", "10 years"),
    new(Unpaid, "377", "No access rule", "Organizing only", "None"),
    new(Facilities, "1,134", "Facilities", "When added", "5 years"),
    new(Intake, "812", "Front desk (until removed)", "Added, removed", "1 year"),
    new(Restricted, "96", "Restricts to: Executive board", "When added", "Longest wins"),
    new(Legal, "41", "Legal", "When added", "Hold: never purge"),
  ];

  /// <summary>The thumbnail strip of the open lease.</summary>
  public static IReadOnlyList<ThumbRow> LeaseThumbs { get; } =
  [
    new("1", PageKind.Letter, 3, 1, false), new("2", PageKind.Letter, 4, 0, false), new("3", PageKind.Letter, 5, 2, true),
    new("4", PageKind.Letter, 6, 1, false), new("5", PageKind.Form, 7, 0, false),
  ];

  /// <summary>The tags of the open lease.</summary>
  public static IReadOnlyList<Tag> LeaseTags { get; } = [Contracts, Facilities];

  private static SolidColorBrush Brush(string hex) => new(Color.Parse(hex));
}