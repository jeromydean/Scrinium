using System.Globalization;
using Scrinium.Ingestion.Rendering;

namespace Scrinium.DocumentGenerator.Samples;

/// <summary>
/// The sample document set (TEST-5): documents 1 to 100 are the hand-designed core (<see cref="SampleCore"/>), 101 and
/// up are generated background documents. Every document is built from the seed and its own number alone, so the set
/// streams (<see cref="Enumerate"/>) and any document can be rebuilt on its own (<see cref="Document"/>). Pure: no
/// clock, no GUIDs, no I/O.
/// </summary>
public static class SampleCorpus
{
  /// <summary>The first background document.</summary>
  public const int FirstBackground = SampleCore.Size + 1;

  /// <summary>Background documents are laid out in blocks of this many consecutive numbers (group sizes).</summary>
  public const int BlockSize = 4;

  /// <summary>Background documents per window of two background patients.</summary>
  public const int PatientWindow = 40;

  private const int CoreAuthors = 12;
  private const int BackgroundAuthors = 40;
  private const int CoreClinicians = 6;
  private const int BackgroundClinicians = 20;
  private const int CoreClinics = 3;
  private const int BackgroundClinics = 10;

  private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

  // How a block of four background numbers splits into groups, and how likely each split is (in 100ths).
  private static readonly (int Weight, int[] Sizes)[] BlockPatterns =
  [
    (40, [1, 1, 1, 1]), (12, [2, 1, 1]), (12, [1, 2, 1]), (11, [1, 1, 2]), (10, [2, 2]), (8, [3, 1]), (7, [1, 3]),
  ];

  // Background format shares (in 100ths) for documents that are not scans; whatever a kind can't take becomes PDF.
  private static readonly (int Weight, SampleFormat Format)[] FormatWeights =
  [
    (74, SampleFormat.Pdf), (12, SampleFormat.Docx), (5, SampleFormat.Xlsx), (3, SampleFormat.Txt), (1, SampleFormat.Pptx),
    (1, SampleFormat.Odt), (1, SampleFormat.Ods), (1, SampleFormat.Odp), (1, SampleFormat.Rtf), (1, SampleFormat.Pdf),
  ];

  // Scan formats: TIFF, JPEG, PNG and image-only PDF, 3:3:2:2.
  private static readonly (int Weight, SampleFormat Format)[] ScanWeights =
  [
    (3, SampleFormat.Tiff), (3, SampleFormat.Jpeg), (2, SampleFormat.Png), (2, SampleFormat.Pdf),
  ];

  private static readonly SampleKind[][] BusinessGroups2 =
  [
    [SampleKind.PurchaseOrder, SampleKind.Invoice], [SampleKind.DeliveryNote, SampleKind.Invoice], [SampleKind.ServiceAgreement, SampleKind.Letter],
    [SampleKind.Letter, SampleKind.Policy], [SampleKind.InspectionReport, SampleKind.Letter], [SampleKind.MeetingMinutes, SampleKind.StatusReport],
  ];

  private static readonly SampleKind[][] BusinessGroups3 =
  [
    [SampleKind.PurchaseOrder, SampleKind.DeliveryNote, SampleKind.Invoice], [SampleKind.ServiceAgreement, SampleKind.Letter, SampleKind.Invoice],
    [SampleKind.MeetingMinutes, SampleKind.StatusReport, SampleKind.TechnicalSpecification],
  ];

  private static readonly SampleKind[][] MedicalGroups2 =
  [
    [SampleKind.VisitNote, SampleKind.Prescription], [SampleKind.VisitNote, SampleKind.LabResults], [SampleKind.ImagingReport, SampleKind.ReferralLetter],
    [SampleKind.DischargeSummary, SampleKind.Prescription], [SampleKind.IntakeForm, SampleKind.VisitNote], [SampleKind.VisitNote, SampleKind.InsuranceClaim],
  ];

  private static readonly SampleKind[][] MedicalGroups3 =
  [
    [SampleKind.VisitNote, SampleKind.LabResults, SampleKind.Prescription], [SampleKind.IntakeForm, SampleKind.VisitNote, SampleKind.Prescription],
    [SampleKind.ImagingReport, SampleKind.VisitNote, SampleKind.InsuranceClaim],
  ];

  private static readonly SampleKind[] BusinessKinds = [.. Enum.GetValues<SampleKind>().Where(k => !SampleText.IsMedical(k))];

  private static readonly SampleKind[] MedicalKinds = [.. Enum.GetValues<SampleKind>().Where(SampleText.IsMedical)];

  private static readonly string[] ClinicSuffixes = ["Family Medicine", "Medical Group", "Health Center", "Community Clinic", "Internal Medicine"];

  /// <summary>Yields documents 1 to <paramref name="count"/>, one at a time.</summary>
  /// <param name="seed">The set's seed.</param>
  /// <param name="count">How many documents; 0 gives none.</param>
  /// <param name="scanShare">The share (0 to 1) of background documents that are scans; the core always has its own.</param>
  /// <param name="fast">
  /// Whether every background document is a one-page PDF with a text layer, the quickest file to process (no
  /// conversion, no OCR), for a large demo set. The core stays as designed.
  /// </param>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="count"/> is negative or <paramref name="scanShare"/> is outside 0 to 1.</exception>
  /// <exception cref="ArgumentException"><paramref name="fast"/> is set with a scan share above 0.</exception>
  public static IEnumerable<SampleDocument> Enumerate(int seed, int count, double scanShare = 0, bool fast = false)
  {
    ArgumentOutOfRangeException.ThrowIfNegative(count);
    CheckMix(scanShare, fast);
    return Iterate(seed, count, scanShare, fast);
  }

  /// <summary>Builds document <paramref name="number"/> of the set.</summary>
  /// <param name="seed">The set's seed.</param>
  /// <param name="number">The document's number, from 1.</param>
  /// <param name="scanShare">The share (0 to 1) of background documents that are scans.</param>
  /// <param name="fast">Whether background documents are one-page text PDFs (see <see cref="Enumerate"/>).</param>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="number"/> is below 1 or <paramref name="scanShare"/> is outside 0 to 1.</exception>
  /// <exception cref="ArgumentException"><paramref name="fast"/> is set with a scan share above 0.</exception>
  public static SampleDocument Document(int seed, int number, double scanShare = 0, bool fast = false)
  {
    ArgumentOutOfRangeException.ThrowIfLessThan(number, 1);
    CheckMix(scanShare, fast);

    if (number == SampleCore.DuplicateNumber)
    {
      SampleDocument original = Build(seed, SampleCore.DuplicateOf, scanShare, fast);
      return original with
      {
        Number = number,
        FileName = "copy-of-" + original.FileName,
        Group = number,
        GroupPosition = 1,
        Reference = original.Reference + "-COPY",
      };
    }

    if (number == SampleCore.RankingSecond)
    {
      // The first of the pair's text with one word changed; its own name and reference.
      SampleDocument first = Build(seed, SampleCore.RankingFirst, scanShare, fast);
      SampleDocument own = Build(seed, number, scanShare, fast);
      string from = SampleCore.RankingLine(SampleCore.RankingFirstWord);
      string to = SampleCore.RankingLine(SampleCore.RankingSecondWord);
      List<IReadOnlyList<string>> pages = [.. first.Pages.Select(page => (IReadOnlyList<string>)[.. page.Select(line => line == from ? to : line)])];
      return own with { Pages = pages, Info = first.Info, Title = first.Title, Date = first.Date };
    }

    return Build(seed, number, scanShare, fast);
  }

  /// <summary>The author of the author pool at <paramref name="index"/>.</summary>
  public static string Author(int seed, int index) => new SampleFaker(seed, index, SampleFaker.AuthorPurpose).FullName();

  /// <summary>The clinician of the pool at <paramref name="index"/>.</summary>
  public static string Clinician(int seed, int index)
  {
    SampleFaker faker = new(seed, index, SampleFaker.ClinicianPurpose);
    return "Dr. " + faker.FullName();
  }

  private static IEnumerable<SampleDocument> Iterate(int seed, int count, double scanShare, bool fast)
  {
    for (int number = 1; number <= count; number++)
    {
      yield return Document(seed, number, scanShare, fast);
    }
  }

  private static void CheckMix(double scanShare, bool fast)
  {
    if (double.IsNaN(scanShare) || scanShare < 0 || scanShare > 1)
    {
      throw new ArgumentOutOfRangeException(nameof(scanShare), scanShare, "The scan share must be from 0 to 1.");
    }

    if (fast && scanShare > 0)
    {
      throw new ArgumentException("A fast set has no scans in the background; its scan share must be 0.", nameof(scanShare));
    }
  }

  private static SampleDocument Build(int seed, int number, double scanShare, bool fast)
  {
    bool core = number <= SampleCore.Size;
    SampleFaker faker = new(seed, number, SampleFaker.DocumentPurpose);
    Shape shape = core ? CoreShape(seed, number) : BackgroundShape(seed, number, scanShare, fast, faker);
    SampleContext context = Context(seed, shape, core);

    DateTime date = context.Date.AddDays(faker.Between(0, 10));
    date = date > SampleFaker.ReferenceDate ? SampleFaker.ReferenceDate : date;
    string reference = Prefix(shape.Kind) + "-" + date.Year.ToString(Invariant) + "-" + number.ToString("D6", Invariant);
    SampleLayout layout = SampleFormats.IsSpreadsheet(shape.Format) ? SampleLayout.Sheet
      : SampleFormats.IsPresentation(shape.Format) ? SampleLayout.Slides
      : SampleLayout.Text;

    List<IReadOnlyList<string>> pages = [.. SampleText.Pages(shape.Kind, context, reference, date, shape.Pages, layout, faker)];
    if (core)
    {
      Plant(pages, number);
    }

    string title = SampleText.Title(shape.Kind, context, reference);
    bool medical = SampleText.IsMedical(shape.Kind);
    bool withoutInfo = core ? SampleCore.WithoutInfo.Contains(number) : faker.Chance(0.1);
    SyntheticDocumentInfo? info = null;
    if (SampleFormats.CanCarryInfo(shape.Format) && !shape.Scanned && !withoutInfo)
    {
      DateTime created = date.AddHours(faker.Between(8, 17)).AddMinutes(faker.Between(0, 59));
      DateTime modified = created.AddDays(faker.Between(0, 20));
      info = new SyntheticDocumentInfo(
        Title: title,
        Author: medical ? context.Clinician : context.Author,
        Subject: KindName(shape.Kind),
        Keywords: KindName(shape.Kind).ToLowerInvariant() + ", " + (medical ? context.Clinic : context.Customer),
        Creator: "Scrinium sample generator",
        Producer: "Scrinium",
        Created: new DateTimeOffset(created, TimeSpan.Zero),
        Modified: new DateTimeOffset(modified > SampleFaker.ReferenceDate ? SampleFaker.ReferenceDate : modified, TimeSpan.Zero));
    }

    return new SampleDocument(
      number,
      FileName(shape, context, reference, date, faker),
      shape.Format,
      shape.Kind,
      medical ? SampleIndustry.Medical : SampleIndustry.Business,
      context.Uploader,
      shape.Group,
      number - shape.Group + 1,
      pages,
      info,
      shape.Scanned,
      title,
      context.Patient?.Id,
      reference)
    {
      Date = DateOnly.FromDateTime(date),

      // Drawn on a PDF page, so only a PDF or a scan can have one; the core stays as designed (ING-8).
      Barcode = !core && (shape.Scanned || shape.Format == SampleFormat.Pdf) ? SampleBarcode.For(seed, number, reference, pages.Count) : null,
    };
  }

  private static void Plant(List<IReadOnlyList<string>> pages, int number)
  {
    foreach ((int page, string line) in SampleCore.Plants.Where(p => p.Number == number).Select(p => (p.Page, p.Line)).Distinct())
    {
      List<string> lines = [.. pages[page - 1]];
      lines.Insert(lines.Count - 1, line);
      pages[page - 1] = lines;
    }
  }

  private static Shape CoreShape(int seed, int number)
  {
    CoreEntry entry = SampleCore.Entry(number);
    SampleFaker group = new(seed, entry.Group, SampleFaker.GroupPurpose);
    SampleUploader uploader = group.Chance(0.6) ? SampleUploader.User : SampleUploader.Admin;
    SamplePatient? patient = entry.Patient is { } index ? SamplePatient.Core(index) : null;
    return new Shape(entry.Kind, entry.Format, entry.Scanned, entry.Pages, entry.Group, uploader, patient);
  }

  private static Shape BackgroundShape(int seed, int number, double scanShare, bool fast, SampleFaker faker)
  {
    // The block's split into groups decides this document's group and position.
    int block = (number - FirstBackground) / BlockSize;
    int blockStart = FirstBackground + (block * BlockSize);
    int[] sizes = Weighted(new SampleFaker(seed, block, SampleFaker.LayoutPurpose), BlockPatterns);
    int groupFirst = blockStart;
    int groupSize = sizes[0];
    foreach (int size in sizes)
    {
      groupSize = size;
      if (number < groupFirst + size)
      {
        break;
      }

      groupFirst += size;
    }

    SampleFaker group = new(seed, groupFirst, SampleFaker.GroupPurpose);
    bool medical = group.Chance(0.5);
    SampleUploader uploader = group.Chance(0.6) ? SampleUploader.User : SampleUploader.Admin;
    SampleKind[][] templates = (medical, groupSize) switch
    {
      (true, 2) => MedicalGroups2,
      (true, 3) => MedicalGroups3,
      (false, 2) => BusinessGroups2,
      (false, 3) => BusinessGroups3,
      _ => [],
    };
    SampleKind[]? template = templates.Length > 0 ? group.Pick(templates) : null;
    int window = (groupFirst - FirstBackground) / PatientWindow;
    SamplePatient? patient = medical ? SamplePatient.Background(seed, SamplePatient.FirstBackgroundNumber + (window * 2) + group.Between(0, 1)) : null;

    // Always roll for a scan, so the other documents don't change with the scan share.
    bool scanned = faker.Chance(scanShare);
    SampleKind kind;
    SampleFormat format;
    if (template is not null)
    {
      kind = template[number - groupFirst];
      format = Weighted(faker, FormatWeights);
      format = Suits(kind, format) ? format : SampleFormat.Pdf;
    }
    else
    {
      SampleKind[] kinds = medical ? MedicalKinds : BusinessKinds;
      format = Weighted(faker, FormatWeights);
      while (!kinds.Any(k => Suits(k, format)))
      {
        format = Weighted(faker, FormatWeights);
      }

      SampleKind[] suited = [.. kinds.Where(k => Suits(k, format))];
      kind = faker.Pick(suited);
    }

    if (fast)
    {
      // One page with a text layer: no conversion (Gotenberg), no OCR, a single page to split and extract.
      return new Shape(kind, SampleFormat.Pdf, false, 1, groupFirst, uploader, patient);
    }

    if (scanned)
    {
      format = Weighted(faker, ScanWeights);
    }

    int pages = format switch
    {
      SampleFormat.Jpeg or SampleFormat.Png => 1,
      SampleFormat.Tiff => faker.Between(2, 3),
      SampleFormat.Pdf when scanned => faker.Between(1, 3),
      _ => PageCount(faker, kind, format),
    };
    return new Shape(kind, format, scanned, pages, groupFirst, uploader, patient);
  }

  private static int PageCount(SampleFaker faker, SampleKind kind, SampleFormat format)
  {
    int roll = faker.Between(1, 200);
    bool shortOnly = SampleText.IsTable(kind) || SampleFormats.IsSpreadsheet(format) || SampleFormats.IsPresentation(format) || kind == SampleKind.Prescription;
    if (roll == 1 && !shortOnly)
    {
      return faker.Between(25, 60);
    }

    if (roll <= 60)
    {
      return shortOnly ? faker.Between(2, 6) : faker.Between(4, 12);
    }

    return faker.Between(1, 3);
  }

  private static SampleContext Context(int seed, Shape shape, bool core)
  {
    SampleFaker faker = new(seed, shape.Group, SampleFaker.ContextPurpose);
    DateTime date = faker.Date(SampleFaker.EarliestDate, SampleFaker.ReferenceDate.AddDays(-15));
    string issuer = faker.Company();
    string issuerAddress = faker.StreetAddress();
    string issuerCity = faker.CityLine();
    string issuerPhone = faker.Phone();
    string customer = faker.Company();
    string customerAddress = faker.StreetAddress();
    string customerCity = faker.CityLine();
    string contact = faker.FullName();
    string author = Author(seed, faker.Between(0, (core ? CoreAuthors : BackgroundAuthors) - 1));
    int clinic = faker.Between(0, (core ? CoreClinics : BackgroundClinics) - 1);
    string clinician = Clinician(seed, faker.Between(0, (core ? CoreClinicians : BackgroundClinicians) - 1));
    SampleFaker clinicFaker = new(seed, clinic, SampleFaker.ClinicPurpose);
    string clinicName = clinicFaker.LastName() + " " + clinicFaker.Pick(ClinicSuffixes);
    return new SampleContext(
      date,
      issuer,
      issuerAddress,
      issuerCity,
      issuerPhone,
      customer,
      customerAddress,
      customerCity,
      contact,
      SampleFaker.Email(contact, customer),
      author,
      "PO-" + date.Year.ToString(Invariant) + "-" + shape.Group.ToString("D6", Invariant),
      shape.Patient,
      clinicName,
      clinicFaker.StreetAddress(),
      clinicFaker.CityLine(),
      clinician,
      shape.Uploader);
  }

  private static string FileName(Shape shape, SampleContext context, string reference, DateTime date, SampleFaker faker)
  {
    string extension = "." + SampleFormats.Extension(shape.Format);
    string kind = SampleFaker.Slug(KindName(shape.Kind), '-');
    string stem = context.Patient is { } patient
      ? kind + "-" + patient.Id + "-" + date.ToString("yyyy-MM-dd", Invariant)
      : kind + "-" + reference + "-" + SampleFaker.Slug(string.Join(' ', context.Customer.Split(' ').Where(word => word is not ("and" or "-")).Take(2)), '-');
    int roll = faker.Between(1, 100);
    if (roll <= 5)
    {
      return stem + "-" + faker.Pick(SampleVocabulary.LongNameSuffixes) + extension;
    }

    if (roll <= 8)
    {
      string id = context.Patient?.Id ?? reference;
      return KindName(shape.Kind) + " " + id + " (copy)" + extension;
    }

    return stem + extension;
  }

  /// <summary>The kind's name in words, e.g. "Purchase Order".</summary>
  public static string KindName(SampleKind kind) => kind switch
  {
    SampleKind.PurchaseOrder => "Purchase Order",
    SampleKind.DeliveryNote => "Delivery Note",
    SampleKind.ServiceAgreement => "Service Agreement",
    SampleKind.MeetingMinutes => "Meeting Minutes",
    SampleKind.StatusReport => "Status Report",
    SampleKind.TechnicalSpecification => "Technical Specification",
    SampleKind.InspectionReport => "Inspection Report",
    SampleKind.PriceList => "Price List",
    SampleKind.WorkLog => "Work Log",
    SampleKind.IntakeForm => "Intake Form",
    SampleKind.VisitNote => "Visit Note",
    SampleKind.LabResults => "Lab Results",
    SampleKind.ImagingReport => "Imaging Report",
    SampleKind.DischargeSummary => "Discharge Summary",
    SampleKind.ReferralLetter => "Referral Letter",
    SampleKind.InsuranceClaim => "Insurance Claim",
    _ => kind.ToString(),
  };

  /// <summary>Whether a document of <paramref name="kind"/> may come in <paramref name="format"/> (as text, not a scan).</summary>
  public static bool Suits(SampleKind kind, SampleFormat format) => format switch
  {
    SampleFormat.Pdf => true,
    SampleFormat.Docx => kind is not (SampleKind.PurchaseOrder or SampleKind.DeliveryNote or SampleKind.PriceList or SampleKind.WorkLog
      or SampleKind.LabResults or SampleKind.Prescription or SampleKind.InsuranceClaim),
    SampleFormat.Xlsx => kind is SampleKind.Invoice or SampleKind.PurchaseOrder or SampleKind.DeliveryNote or SampleKind.PriceList
      or SampleKind.WorkLog or SampleKind.LabResults or SampleKind.InsuranceClaim,
    SampleFormat.Ods => kind is SampleKind.Invoice or SampleKind.PurchaseOrder or SampleKind.PriceList or SampleKind.LabResults or SampleKind.InsuranceClaim,
    SampleFormat.Txt => kind is SampleKind.MeetingMinutes or SampleKind.Letter or SampleKind.WorkLog or SampleKind.VisitNote,
    SampleFormat.Pptx or SampleFormat.Odp => kind is SampleKind.StatusReport or SampleKind.MeetingMinutes,
    SampleFormat.Odt or SampleFormat.Rtf => kind is SampleKind.ServiceAgreement or SampleKind.MeetingMinutes or SampleKind.Policy or SampleKind.Letter
      or SampleKind.TechnicalSpecification or SampleKind.DischargeSummary or SampleKind.ReferralLetter or SampleKind.VisitNote,
    _ => false,
  };

  private static string Prefix(SampleKind kind) => kind switch
  {
    SampleKind.Invoice => "INV",
    SampleKind.PurchaseOrder => "PO",
    SampleKind.DeliveryNote => "DN",
    SampleKind.ServiceAgreement => "SA",
    SampleKind.MeetingMinutes => "MIN",
    SampleKind.StatusReport => "SR",
    SampleKind.Policy => "POL",
    SampleKind.Letter => "LTR",
    SampleKind.TechnicalSpecification => "SPEC",
    SampleKind.InspectionReport => "INSP",
    SampleKind.PriceList => "PL",
    SampleKind.WorkLog => "LOG",
    SampleKind.IntakeForm => "INT",
    SampleKind.VisitNote => "VN",
    SampleKind.LabResults => "LAB",
    SampleKind.ImagingReport => "IMG",
    SampleKind.DischargeSummary => "DS",
    SampleKind.ReferralLetter => "REF",
    SampleKind.Prescription => "RX",
    SampleKind.InsuranceClaim => "CLM",
    _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown kind."),
  };

  private static T Weighted<T>(SampleFaker faker, (int Weight, T Value)[] choices)
  {
    int roll = faker.Between(1, choices.Sum(c => c.Weight));
    foreach ((int weight, T value) in choices)
    {
      roll -= weight;
      if (roll <= 0)
      {
        return value;
      }
    }

    return choices[^1].Value;
  }

  // What a document is before its text is written.
  private sealed record Shape(SampleKind Kind, SampleFormat Format, bool Scanned, int Pages, int Group, SampleUploader Uploader, SamplePatient? Patient);
}