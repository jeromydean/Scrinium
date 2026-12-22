namespace Scrinium.DocumentGenerator.Samples;

/// <summary>
/// The hand-designed core of the sample set: documents 1 to 100, the same for every seed and count (only the
/// generated details differ by seed). It holds the planted search targets, the twelve core patients' documents
/// and the scans. Half business, half medical.
/// </summary>
public static class SampleCore
{
  /// <summary>How many documents the core has.</summary>
  public const int Size = 100;

  /// <summary>The document uploaded twice: <see cref="DuplicateNumber"/> has exactly its bytes.</summary>
  public const int DuplicateOf = 21;

  /// <summary>The document whose bytes are exactly <see cref="DuplicateOf"/>'s (dedup).</summary>
  public const int DuplicateNumber = 100;

  /// <summary>The first of the ranking pair: it holds <see cref="RankingFirstWord"/>.</summary>
  public const int RankingFirst = 44;

  /// <summary>The second of the ranking pair: <see cref="RankingFirst"/>'s text with <see cref="RankingSecondWord"/> instead.</summary>
  public const int RankingSecond = 45;

  /// <summary>The word only <see cref="RankingFirst"/>'s decision line holds.</summary>
  public const string RankingFirstWord = "approved";

  /// <summary>The word only <see cref="RankingSecond"/>'s decision line holds.</summary>
  public const string RankingSecondWord = "postponed";

  /// <summary>The ranking pair's decision line with <paramref name="word"/>.</summary>
  public static string RankingLine(string word) => "Decision: the quarterly budget review was " + word + " by the committee.";

  /// <summary>The documents that carry no document properties although their format could.</summary>
  public static IReadOnlySet<int> WithoutInfo { get; } = new HashSet<int> { 14, 23, 26, 35, 47, 49, 63, 69, 78, 83, 94 };

  /// <summary>The core documents, index <c>n - 1</c> for document <c>n</c>.</summary>
  public static IReadOnlyList<CoreEntry> Entries { get; } =
  [
    new(1, SampleIndustry.Business, SampleKind.PurchaseOrder, SampleFormat.Pdf, 2, 1, null, false),
    new(2, SampleIndustry.Business, SampleKind.DeliveryNote, SampleFormat.Pdf, 1, 1, null, false),
    new(3, SampleIndustry.Business, SampleKind.Invoice, SampleFormat.Pdf, 2, 1, null, false),
    new(4, SampleIndustry.Medical, SampleKind.IntakeForm, SampleFormat.Pdf, 2, 4, 1, false),
    new(5, SampleIndustry.Medical, SampleKind.VisitNote, SampleFormat.Docx, 2, 4, 1, false),
    new(6, SampleIndustry.Medical, SampleKind.LabResults, SampleFormat.Xlsx, 1, 4, 1, false),
    new(7, SampleIndustry.Business, SampleKind.Letter, SampleFormat.Pdf, 1, 7, null, false),
    new(8, SampleIndustry.Business, SampleKind.Policy, SampleFormat.Docx, 3, 7, null, false),
    new(9, SampleIndustry.Business, SampleKind.ServiceAgreement, SampleFormat.Pdf, 4, 9, null, false),
    new(10, SampleIndustry.Medical, SampleKind.Prescription, SampleFormat.Pdf, 1, 10, 2, false),
    new(11, SampleIndustry.Medical, SampleKind.ReferralLetter, SampleFormat.Tiff, 2, 11, 2, true),
    new(12, SampleIndustry.Business, SampleKind.TechnicalSpecification, SampleFormat.Pdf, 40, 12, null, false),
    new(13, SampleIndustry.Medical, SampleKind.DischargeSummary, SampleFormat.Pdf, 3, 13, 1, false),
    new(14, SampleIndustry.Business, SampleKind.MeetingMinutes, SampleFormat.Pdf, 2, 14, null, false),
    new(15, SampleIndustry.Business, SampleKind.Invoice, SampleFormat.Pdf, 1, 15, null, false),
    new(16, SampleIndustry.Business, SampleKind.PriceList, SampleFormat.Xlsx, 2, 16, null, false),
    new(17, SampleIndustry.Medical, SampleKind.VisitNote, SampleFormat.Pdf, 2, 17, 3, false),
    new(18, SampleIndustry.Medical, SampleKind.Prescription, SampleFormat.Pdf, 1, 17, 3, false),
    new(19, SampleIndustry.Medical, SampleKind.LabResults, SampleFormat.Pdf, 1, 17, 3, false),
    new(20, SampleIndustry.Business, SampleKind.DeliveryNote, SampleFormat.Jpeg, 1, 20, null, true),
    new(21, SampleIndustry.Business, SampleKind.Invoice, SampleFormat.Pdf, 2, 21, null, false),
    new(22, SampleIndustry.Business, SampleKind.StatusReport, SampleFormat.Pdf, 3, 22, null, false),
    new(23, SampleIndustry.Medical, SampleKind.ImagingReport, SampleFormat.Pdf, 2, 23, 4, false),
    new(24, SampleIndustry.Medical, SampleKind.InsuranceClaim, SampleFormat.Xlsx, 1, 24, 4, false),
    new(25, SampleIndustry.Business, SampleKind.WorkLog, SampleFormat.Txt, 2, 25, null, false),
    new(26, SampleIndustry.Business, SampleKind.Letter, SampleFormat.Docx, 1, 26, null, false),
    new(27, SampleIndustry.Business, SampleKind.StatusReport, SampleFormat.Pptx, 3, 27, null, false),
    new(28, SampleIndustry.Medical, SampleKind.IntakeForm, SampleFormat.Pdf, 2, 28, 5, false),
    new(29, SampleIndustry.Medical, SampleKind.VisitNote, SampleFormat.Pdf, 2, 28, 5, false),
    new(30, SampleIndustry.Business, SampleKind.Letter, SampleFormat.Docx, 2, 30, null, false),
    new(31, SampleIndustry.Business, SampleKind.InspectionReport, SampleFormat.Pdf, 3, 30, null, false),
    new(32, SampleIndustry.Medical, SampleKind.LabResults, SampleFormat.Pdf, 1, 32, 6, false),
    new(33, SampleIndustry.Business, SampleKind.ServiceAgreement, SampleFormat.Odt, 3, 33, null, false),
    new(34, SampleIndustry.Medical, SampleKind.DischargeSummary, SampleFormat.Docx, 3, 34, 3, false),
    new(35, SampleIndustry.Business, SampleKind.PurchaseOrder, SampleFormat.Pdf, 1, 35, null, false),
    new(36, SampleIndustry.Business, SampleKind.Invoice, SampleFormat.Pdf, 1, 35, null, false),
    new(37, SampleIndustry.Business, SampleKind.Policy, SampleFormat.Pdf, 32, 37, null, false),
    new(38, SampleIndustry.Medical, SampleKind.ReferralLetter, SampleFormat.Pdf, 1, 38, 6, false),
    new(39, SampleIndustry.Medical, SampleKind.Prescription, SampleFormat.Jpeg, 1, 39, 7, true),
    new(40, SampleIndustry.Business, SampleKind.MeetingMinutes, SampleFormat.Docx, 2, 40, null, false),
    new(41, SampleIndustry.Medical, SampleKind.VisitNote, SampleFormat.Txt, 1, 41, 7, false),
    new(42, SampleIndustry.Medical, SampleKind.ImagingReport, SampleFormat.Pdf, 2, 41, 7, false),
    new(43, SampleIndustry.Business, SampleKind.PriceList, SampleFormat.Ods, 1, 43, null, false),
    new(44, SampleIndustry.Business, SampleKind.MeetingMinutes, SampleFormat.Pdf, 2, 44, null, false),
    new(45, SampleIndustry.Business, SampleKind.MeetingMinutes, SampleFormat.Pdf, 2, 45, null, false),
    new(46, SampleIndustry.Medical, SampleKind.IntakeForm, SampleFormat.Pdf, 2, 46, 8, false),
    new(47, SampleIndustry.Medical, SampleKind.VisitNote, SampleFormat.Pdf, 1, 46, 8, false),
    new(48, SampleIndustry.Medical, SampleKind.Prescription, SampleFormat.Pdf, 1, 46, 8, false),
    new(49, SampleIndustry.Business, SampleKind.TechnicalSpecification, SampleFormat.Docx, 4, 49, null, false),
    new(50, SampleIndustry.Business, SampleKind.Invoice, SampleFormat.Png, 1, 50, null, true),
    new(51, SampleIndustry.Medical, SampleKind.LabResults, SampleFormat.Pdf, 2, 51, 9, false),
    new(52, SampleIndustry.Medical, SampleKind.ReferralLetter, SampleFormat.Tiff, 3, 51, 9, true),
    new(53, SampleIndustry.Business, SampleKind.DeliveryNote, SampleFormat.Pdf, 1, 53, null, false),
    new(54, SampleIndustry.Business, SampleKind.Invoice, SampleFormat.Pdf, 1, 53, null, false),
    new(55, SampleIndustry.Business, SampleKind.DeliveryNote, SampleFormat.Jpeg, 1, 55, null, true),
    new(56, SampleIndustry.Medical, SampleKind.DischargeSummary, SampleFormat.Pdf, 3, 56, 9, false),
    new(57, SampleIndustry.Medical, SampleKind.InsuranceClaim, SampleFormat.Pdf, 2, 57, 1, false),
    new(58, SampleIndustry.Business, SampleKind.Letter, SampleFormat.Docx, 1, 58, null, false),
    new(59, SampleIndustry.Medical, SampleKind.VisitNote, SampleFormat.Pdf, 2, 59, 10, false),
    new(60, SampleIndustry.Medical, SampleKind.LabResults, SampleFormat.Ods, 1, 59, 10, false),
    new(61, SampleIndustry.Medical, SampleKind.Prescription, SampleFormat.Pdf, 1, 59, 10, false),
    new(62, SampleIndustry.Business, SampleKind.StatusReport, SampleFormat.Odp, 2, 62, null, false),
    new(63, SampleIndustry.Business, SampleKind.InspectionReport, SampleFormat.Pdf, 2, 63, null, false),
    new(64, SampleIndustry.Business, SampleKind.InspectionReport, SampleFormat.Pdf, 26, 64, null, false),
    new(65, SampleIndustry.Medical, SampleKind.ImagingReport, SampleFormat.Pdf, 1, 65, 11, false),
    new(66, SampleIndustry.Business, SampleKind.Letter, SampleFormat.Rtf, 1, 66, null, false),
    new(67, SampleIndustry.Medical, SampleKind.IntakeForm, SampleFormat.Pdf, 2, 67, 11, false),
    new(68, SampleIndustry.Medical, SampleKind.VisitNote, SampleFormat.Docx, 2, 67, 11, false),
    new(69, SampleIndustry.Business, SampleKind.PurchaseOrder, SampleFormat.Pdf, 1, 69, null, false),
    new(70, SampleIndustry.Medical, SampleKind.DischargeSummary, SampleFormat.Rtf, 2, 70, 12, false),
    new(71, SampleIndustry.Business, SampleKind.WorkLog, SampleFormat.Txt, 2, 71, null, false),
    new(72, SampleIndustry.Medical, SampleKind.IntakeForm, SampleFormat.Pdf, 2, 72, 12, false),
    new(73, SampleIndustry.Medical, SampleKind.VisitNote, SampleFormat.Pdf, 1, 72, 12, false),
    new(74, SampleIndustry.Medical, SampleKind.LabResults, SampleFormat.Xlsx, 1, 72, 12, false),
    new(75, SampleIndustry.Business, SampleKind.Policy, SampleFormat.Odt, 3, 75, null, false),
    new(76, SampleIndustry.Medical, SampleKind.InsuranceClaim, SampleFormat.Pdf, 1, 76, 2, false),
    new(77, SampleIndustry.Medical, SampleKind.Prescription, SampleFormat.Pdf, 1, 77, 1, false),
    new(78, SampleIndustry.Business, SampleKind.Invoice, SampleFormat.Pdf, 1, 78, null, false),
    new(79, SampleIndustry.Medical, SampleKind.ReferralLetter, SampleFormat.Pdf, 1, 79, 4, false),
    new(80, SampleIndustry.Business, SampleKind.ServiceAgreement, SampleFormat.Pdf, 2, 80, null, false),
    new(81, SampleIndustry.Medical, SampleKind.DischargeSummary, SampleFormat.Pdf, 3, 81, 2, false),
    new(82, SampleIndustry.Medical, SampleKind.VisitNote, SampleFormat.Pdf, 2, 82, 5, false),
    new(83, SampleIndustry.Business, SampleKind.PriceList, SampleFormat.Pdf, 1, 83, null, false),
    new(84, SampleIndustry.Medical, SampleKind.ImagingReport, SampleFormat.Png, 1, 84, 10, true),
    new(85, SampleIndustry.Business, SampleKind.PurchaseOrder, SampleFormat.Xlsx, 1, 85, null, false),
    new(86, SampleIndustry.Business, SampleKind.DeliveryNote, SampleFormat.Pdf, 1, 85, null, false),
    new(87, SampleIndustry.Medical, SampleKind.LabResults, SampleFormat.Pdf, 1, 87, 8, false),
    new(88, SampleIndustry.Medical, SampleKind.InsuranceClaim, SampleFormat.Ods, 1, 88, 6, false),
    new(89, SampleIndustry.Business, SampleKind.StatusReport, SampleFormat.Pptx, 2, 89, null, false),
    new(90, SampleIndustry.Medical, SampleKind.VisitNote, SampleFormat.Pdf, 2, 90, 4, true),
    new(91, SampleIndustry.Medical, SampleKind.InsuranceClaim, SampleFormat.Pdf, 1, 91, 11, false),
    new(92, SampleIndustry.Business, SampleKind.StatusReport, SampleFormat.Odp, 2, 92, null, false),
    new(93, SampleIndustry.Medical, SampleKind.ReferralLetter, SampleFormat.Tiff, 2, 93, 5, true),
    new(94, SampleIndustry.Business, SampleKind.PurchaseOrder, SampleFormat.Pdf, 1, 94, null, false),
    new(95, SampleIndustry.Medical, SampleKind.VisitNote, SampleFormat.Pdf, 1, 95, 9, false),
    new(96, SampleIndustry.Business, SampleKind.Letter, SampleFormat.Pdf, 1, 96, null, true),
    new(97, SampleIndustry.Medical, SampleKind.Prescription, SampleFormat.Pdf, 1, 97, 12, false),
    new(98, SampleIndustry.Business, SampleKind.ServiceAgreement, SampleFormat.Docx, 3, 98, null, false),
    new(99, SampleIndustry.Medical, SampleKind.VisitNote, SampleFormat.Pdf, 1, 99, 7, false),
    new(100, SampleIndustry.Business, SampleKind.Invoice, SampleFormat.Pdf, 2, 100, null, false),
  ];

  /// <summary>Every planted line, by document and page.</summary>
  public static IReadOnlyList<SamplePlant> Plants { get; } = BuildPlants();

  /// <summary>The core entry of document <paramref name="number"/> (1 to <see cref="Size"/>).</summary>
  public static CoreEntry Entry(int number)
  {
    ArgumentOutOfRangeException.ThrowIfLessThan(number, 1);
    ArgumentOutOfRangeException.ThrowIfGreaterThan(number, Size);
    return Entries[number - 1];
  }

  /// <summary>The synthetic patient id of a core patient, e.g. <c>SYN-MRN-000003</c>.</summary>
  public static string PatientId(int index) => SamplePatient.IdFor(index);

  /// <summary>
  /// The planted search targets whose documents are all among the first <paramref name="count"/>, for
  /// <c>expected-searches.json</c>: each needle word, the phrase, the accented name, the medical code, lab test and drug,
  /// and each core patient's id and last name.
  /// </summary>
  public static IReadOnlyList<ExpectedSearch> ExpectedSearches(int count)
  {
    List<ExpectedSearch> searches = [];
    foreach (IGrouping<string, SamplePlant> target in Plants.Where(p => p.Number != RankingFirst).GroupBy(p => p.Query))
    {
      List<int> documents = [.. target.Select(p => p.Number).Distinct().Order()];
      Dictionary<int, IReadOnlyList<int>> pages = documents.ToDictionary(n => n, n => (IReadOnlyList<int>)[.. target.Where(p => p.Number == n).Select(p => p.Page).Order()]);
      searches.Add(new ExpectedSearch(target.Key, KindOf(target.Key, documents), documents, pages));
    }

    foreach (CorePatient patient in SampleVocabulary.CorePatients)
    {
      List<int> documents = [.. Entries.Where(e => e.Patient == patient.Index).Select(e => e.Number)];
      Dictionary<int, IReadOnlyList<int>> pages = documents.ToDictionary(n => n, n => (IReadOnlyList<int>)[.. Enumerable.Range(1, Entry(n).Pages)]);
      searches.Add(new ExpectedSearch(PatientId(patient.Index), "patient", documents, pages));
      searches.Add(new ExpectedSearch(patient.LastName, "patient", documents, pages));
    }

    return [.. searches.Where(s => s.Documents.All(n => n <= count))];
  }

  private static string KindOf(string query, List<int> documents)
  {
    if (query == SampleVocabulary.Phrase)
    {
      return "phrase";
    }

    if (query is "zoe" or "bronnimann")
    {
      return "accent";
    }

    if (query == SampleVocabulary.PlantedIcdCode || query == SampleVocabulary.PlantedLabToken || query == SampleVocabulary.PlantedDrug)
    {
      return "code";
    }

    CoreEntry entry = Entry(documents[0]);
    if (entry.Scanned)
    {
      return "ocr";
    }

    return entry.Format == SampleFormat.Pdf ? "word" : "converted";
  }

  private static List<SamplePlant> BuildPlants()
  {
    List<SamplePlant> plants =
    [
      Needle(12, 7, "zephyrine", "Calibration note: the zephyrine reference gauge is checked before each test run."),
      Needle(3, 1, "quillmarrow", "Customer note: ship to the quillmarrow loading bay at the rear entrance."),
      Needle(37, 20, "brindlewick", "Exception: the brindlewick archive room keeps its own access log."),
      Needle(52, 2, "vantorquel", "Referral code word: vantorquel"),
      Needle(55, 1, "marlowfen", "Received at dock marlowfen"),
      Needle(16, 2, "ostrevane", "ostrevane"),
      Needle(27, 2, "caldryth", "Pilot site: caldryth depot"),
      Needle(8, 2, "pellucine", "Scope: the pellucine laboratory follows the same rules as the main office."),
      Needle(81, 2, "thistlegrove", "Discharged to the thistlegrove rehabilitation unit for two weeks."),
      Needle(75, 1, "ambervault", "This policy also applies to the ambervault storage site."),
      Needle(66, 1, "rookesbury", "Please send the signed copy to our rookesbury office."),
      Needle(90, 2, "glimmerholt", "Seen at the glimmerholt satellite clinic"),
      new(9, 1, "This agreement remains " + SampleVocabulary.Phrase + ".", SampleVocabulary.Phrase),
      new(33, 1, "This agreement remains " + SampleVocabulary.Phrase + ".", SampleVocabulary.Phrase),
      new(58, 1, "The enclosed contract is " + SampleVocabulary.Phrase + ".", SampleVocabulary.Phrase),
      new(30, 1, "Contact: " + SampleVocabulary.AccentedName + ", records coordinator", "zoe"),
      new(30, 1, "Contact: " + SampleVocabulary.AccentedName + ", records coordinator", "bronnimann"),
      new(71, 1, "Handed over to " + SampleVocabulary.AccentedName + " at shift change", "zoe"),
      new(71, 1, "Handed over to " + SampleVocabulary.AccentedName + " at shift change", "bronnimann"),
      new(19, 1, SampleVocabulary.PlantedLabTest.Name + "\t" + SampleVocabulary.PlantedLabTest.Loinc + "\t9.4\t%\t4.0-5.6\tH", SampleVocabulary.PlantedLabToken),
      new(18, 1, "Rx: " + SampleVocabulary.PlantedDrug + " 500 mg tablet - take one tablet by mouth twice daily with meals.", SampleVocabulary.PlantedDrug),
      new(77, 1, "Rx: " + SampleVocabulary.PlantedDrug + " 500 mg tablet - take one tablet by mouth twice daily with meals.", SampleVocabulary.PlantedDrug),
      new(RankingFirst, 1, RankingLine(RankingFirstWord), RankingFirstWord),
    ];

    foreach (int number in new[] { 5, 13, 17, 34 })
    {
      plants.Add(new(number, 1, "Diagnosis: " + SampleVocabulary.PlantedIcdCode + " " + SampleVocabulary.PlantedIcdDescription, SampleVocabulary.PlantedIcdCode));
    }

    return plants;
  }

  private static SamplePlant Needle(int number, int page, string word, string line) => new(number, page, line, word);
}