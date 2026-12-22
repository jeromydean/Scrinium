namespace Scrinium.DocumentGenerator.Samples;

/// <summary>
/// The sample set's own words: the marker, the planted search targets, the fixed core patients, the medical code
/// lists and the business wording. People, companies and addresses come from Bogus (<see cref="SampleFaker"/>);
/// everything here is fixed. The planted words appear nowhere else: the pools below leave them out.
/// </summary>
public static class SampleVocabulary
{
  /// <summary>The word on every page of every sample document, so one search finds the whole set.</summary>
  public const string Marker = "scriniumsample";

  /// <summary>The last line of every page.</summary>
  public const string FooterLine = Marker + " - Synthetic test document made by Scrinium; no real data.";

  /// <summary>The first line of every page of a medical document.</summary>
  public const string MedicalBanner = "SYNTHETIC SAMPLE - NOT A REAL PATIENT RECORD";

  /// <summary>The phrase planted on exactly three core documents.</summary>
  public const string Phrase = "pending final countersignature by both parties";

  /// <summary>The ICD-10 code planted on a known set of core discharge summaries and visit notes.</summary>
  public const string PlantedIcdCode = "E11.9";

  /// <summary>The description of <see cref="PlantedIcdCode"/>.</summary>
  public const string PlantedIcdDescription = "Type 2 diabetes mellitus without complications";

  /// <summary>The lab test flagged high on exactly one core lab report; <see cref="PlantedLabToken"/> is the word to search for.</summary>
  public static readonly LabTest PlantedLabTest = new("4548-4", "Hemoglobin A1c", "%", 4.0m, 5.6m);

  /// <summary>The one word of <see cref="PlantedLabTest"/> that no other lab test has.</summary>
  public const string PlantedLabToken = "A1c";

  /// <summary>The drug planted on exactly two core prescriptions.</summary>
  public const string PlantedDrug = "metformin";

  /// <summary>The accented name planted in one core DOCX and one core TXT, for accent folding.</summary>
  public const string AccentedName = "Zoë Brönnimann-Lefèvre";

  /// <summary>
  /// Invented words, each planted on exactly one page of one core document (<see cref="SampleCore.Plants"/>).
  /// None is an English word or a name Bogus knows.
  /// </summary>
  public static IReadOnlyList<string> NeedleWords { get; } =
  [
    "zephyrine", "quillmarrow", "brindlewick", "vantorquel", "marlowfen", "ostrevane",
    "caldryth", "pellucine", "thistlegrove", "ambervault", "rookesbury", "glimmerholt",
  ];

  /// <summary>
  /// The twelve core patients. Their names are fixed and unusual on purpose, so a search for one finds exactly that
  /// patient's documents; <see cref="SampleFaker"/> never makes a person with one of these last names.
  /// </summary>
  public static IReadOnlyList<CorePatient> CorePatients { get; } =
  [
    new(1, "Odalys", "Quenneville", new DateOnly(1958, 4, 17), "F"),
    new(2, "Bertrand", "Okonkwo-Hale", new DateOnly(1971, 11, 2), "M"),
    new(3, "Marisol", "Vandersloot", new DateOnly(1949, 6, 23), "F"),
    new(4, "Tobiah", "Strathearn", new DateOnly(1986, 1, 9), "M"),
    new(5, "Ingeborg", "Calloway-Ruiz", new DateOnly(1993, 8, 30), "F"),
    new(6, "Desmond", "Achterberg", new DateOnly(2004, 3, 14), "M"),
    new(7, "Philippa", "Wetherspoon-Ayala", new DateOnly(1965, 9, 5), "F"),
    new(8, "Casimir", "Lindqvist-Obi", new DateOnly(1978, 12, 21), "M"),
    new(9, "Rosalind", "Featherstonhaugh", new DateOnly(1952, 2, 28), "F"),
    new(10, "Augustin", "Mbeki-Larsen", new DateOnly(1999, 5, 11), "M"),
    new(11, "Henrietta", "Quarshie-Dunmore", new DateOnly(1983, 7, 19), "F"),
    new(12, "Leopold", "Vasquez-Tremblay", new DateOnly(2011, 10, 3), "M"),
  ];

  /// <summary>Common ICD-10 diagnosis codes (public, identify nobody), without <see cref="PlantedIcdCode"/>.</summary>
  public static IReadOnlyList<(string Code, string Description)> IcdCodes { get; } =
  [
    ("I10", "Essential (primary) hypertension"),
    ("J06.9", "Acute upper respiratory infection, unspecified"),
    ("M54.50", "Low back pain, unspecified"),
    ("E78.5", "Hyperlipidemia, unspecified"),
    ("K21.9", "Gastro-esophageal reflux disease without esophagitis"),
    ("J45.909", "Unspecified asthma, uncomplicated"),
    ("F41.1", "Generalized anxiety disorder"),
    ("N39.0", "Urinary tract infection, site not specified"),
    ("R51.9", "Headache, unspecified"),
    ("M17.11", "Unilateral primary osteoarthritis, right knee"),
    ("J20.9", "Acute bronchitis, unspecified"),
    ("S93.402A", "Sprain of unspecified ligament of left ankle, initial encounter"),
    ("H10.9", "Unspecified conjunctivitis"),
    ("R10.9", "Unspecified abdominal pain"),
    ("E03.9", "Hypothyroidism, unspecified"),
    ("D50.9", "Iron deficiency anemia, unspecified"),
    ("G43.909", "Migraine, unspecified, not intractable"),
    ("R05.9", "Cough, unspecified"),
    ("I48.91", "Unspecified atrial fibrillation"),
    ("J30.9", "Allergic rhinitis, unspecified"),
  ];

  /// <summary>Common lab tests with LOINC codes and adult reference ranges, without <see cref="PlantedLabTest"/>.</summary>
  public static IReadOnlyList<LabTest> LabTests { get; } =
  [
    new("2345-7", "Glucose", "mg/dL", 70m, 99m),
    new("2160-0", "Creatinine", "mg/dL", 0.6m, 1.3m),
    new("3094-0", "Urea nitrogen (BUN)", "mg/dL", 7m, 20m),
    new("2951-2", "Sodium", "mmol/L", 135m, 145m),
    new("2823-3", "Potassium", "mmol/L", 3.5m, 5.1m),
    new("2075-0", "Chloride", "mmol/L", 98m, 107m),
    new("2028-9", "Carbon dioxide", "mmol/L", 22m, 29m),
    new("17861-6", "Calcium", "mg/dL", 8.6m, 10.3m),
    new("718-7", "Hemoglobin", "g/dL", 12.0m, 17.5m),
    new("4544-3", "Hematocrit", "%", 36m, 52m),
    new("6690-2", "Leukocytes (WBC)", "10*3/uL", 4.0m, 11.0m),
    new("777-3", "Platelets", "10*3/uL", 150m, 400m),
    new("2093-3", "Cholesterol, total", "mg/dL", 120m, 199m),
    new("2571-8", "Triglycerides", "mg/dL", 40m, 149m),
    new("2085-9", "HDL cholesterol", "mg/dL", 40m, 90m),
    new("13457-7", "LDL cholesterol, calculated", "mg/dL", 50m, 99m),
    new("3016-3", "Thyrotropin (TSH)", "mIU/L", 0.4m, 4.0m),
    new("1742-6", "Alanine aminotransferase (ALT)", "U/L", 7m, 56m),
    new("1920-8", "Aspartate aminotransferase (AST)", "U/L", 10m, 40m),
  ];

  /// <summary>Common drugs with a strength, without <see cref="PlantedDrug"/>.</summary>
  public static IReadOnlyList<string> Drugs { get; } =
  [
    "lisinopril 10 mg tablet", "atorvastatin 20 mg tablet", "amlodipine 5 mg tablet", "levothyroxine 50 mcg tablet",
    "omeprazole 20 mg capsule", "albuterol 90 mcg inhaler", "sertraline 50 mg tablet", "amoxicillin 500 mg capsule",
    "ibuprofen 400 mg tablet", "losartan 50 mg tablet", "montelukast 10 mg tablet", "cetirizine 10 mg tablet",
    "prednisone 10 mg tablet", "gabapentin 300 mg capsule", "hydrochlorothiazide 25 mg tablet", "fluticasone 50 mcg nasal spray",
    "azithromycin 250 mg tablet", "pantoprazole 40 mg tablet", "metoprolol succinate 25 mg tablet", "naproxen 250 mg tablet",
  ];

  /// <summary>How each prescription is taken.</summary>
  public static IReadOnlyList<string> Directions { get; } =
  [
    "Take one tablet by mouth once daily.", "Take one tablet by mouth twice daily with food.", "Take one capsule by mouth every 8 hours for 7 days.",
    "Inhale two puffs every 4 to 6 hours as needed.", "Use one spray in each nostril once daily.", "Take one tablet at bedtime.",
  ];

  /// <summary>CPT-style procedure codes and descriptions for claims.</summary>
  public static IReadOnlyList<(string Code, string Description)> Procedures { get; } =
  [
    ("99213", "Office visit, established patient, low complexity"),
    ("99203", "Office visit, new patient, low complexity"),
    ("80053", "Comprehensive metabolic panel"),
    ("85025", "Complete blood count with differential"),
    ("71046", "Chest X-ray, two views"),
    ("93000", "Electrocardiogram with interpretation"),
    ("36415", "Venipuncture"),
    ("81003", "Urinalysis, automated"),
    ("73562", "X-ray knee, three views"),
    ("90471", "Immunization administration"),
  ];

  /// <summary>Imaging studies with a normal and an abnormal finding and an impression each.</summary>
  public static IReadOnlyList<(string Study, string Finding, string Impression)> ImagingStudies { get; } =
  [
    ("Chest X-ray, PA and lateral", "The lungs are clear. Heart size is within normal limits. No pleural effusion.", "No acute cardiopulmonary process."),
    ("MRI lumbar spine without contrast", "Mild disc desiccation at L4-L5 with a small central protrusion. No canal stenosis.", "Mild degenerative change at L4-L5."),
    ("CT abdomen and pelvis with contrast", "The liver, spleen and pancreas appear unremarkable. No free fluid.", "No acute abdominal finding."),
    ("Ultrasound right upper quadrant", "The gallbladder contains several small mobile stones. No wall thickening.", "Cholelithiasis without cholecystitis."),
    ("X-ray left ankle, three views", "No fracture or dislocation. Mild soft tissue swelling laterally.", "Soft tissue swelling without fracture."),
    ("MRI right knee without contrast", "Small tear of the posterior horn of the medial meniscus. Ligaments intact.", "Medial meniscus tear."),
  ];

  /// <summary>Complaints a visit can be about.</summary>
  public static IReadOnlyList<string> Complaints { get; } =
  [
    "follow-up of blood pressure", "cough and sore throat for five days", "lower back pain after lifting", "annual wellness visit",
    "fatigue and poor sleep", "left ankle injury while running", "headaches twice a week", "medication review",
  ];

  /// <summary>Services and goods for business documents.</summary>
  public static IReadOnlyList<string> Services { get; } =
  [
    "quarterly maintenance visit", "on-site installation", "annual software subscription", "safety inspection",
    "consulting hours", "replacement parts kit", "freight and handling", "training workshop", "support retainer",
    "calibration service", "data migration", "equipment rental",
  ];

  /// <summary>Topics for meetings, reports and policies.</summary>
  public static IReadOnlyList<string> Topics { get; } =
  [
    "budget planning", "supplier review", "office relocation", "customer onboarding", "warehouse safety",
    "IT security", "travel expenses", "quality assurance", "hiring plan", "product launch", "records retention",
    "remote work", "vendor contracts", "energy efficiency",
  ];

  /// <summary>Sentences that fit any business document (no planted words).</summary>
  public static IReadOnlyList<string> BusinessSentences { get; } =
  [
    "All amounts are stated in US dollars and exclude applicable taxes unless noted otherwise.",
    "Please contact the account manager listed above with any questions about this document.",
    "The parties agree to review the arrangement at the end of each calendar quarter.",
    "Delivery dates are estimates and may change with carrier availability.",
    "Payment is due within thirty days of the invoice date by bank transfer.",
    "Any change to the scope requires a written change request approved by both sides.",
    "The team confirmed that the open items from the previous review were closed.",
    "Records related to this matter are kept for seven years in line with the retention schedule.",
    "Late payments may incur a service charge of one percent per month.",
    "The attached schedule lists the milestones and the responsible owners.",
    "Our records show the equipment was inspected and found in working order.",
    "Spare parts are stocked at the regional warehouse and ship within two business days.",
    "The steering group will meet again after the supplier responses are received.",
    "This document supersedes all earlier versions distributed to the department.",
    "Employees must complete the related training before the end of the month.",
    "The figures below were reconciled against the general ledger at month end.",
    "Customer feedback from the last survey was mostly positive about response times.",
    "Access to the shared drive is limited to the project members named above.",
  ];

  /// <summary>Sentences that fit any medical document (no planted words).</summary>
  public static IReadOnlyList<string> MedicalSentences { get; } =
  [
    "The patient was counseled on diet, exercise and medication adherence.",
    "Vital signs were within normal limits at the time of the visit.",
    "No known drug allergies were reported.",
    "The patient verbalized understanding of the plan and agreed to follow up.",
    "Return precautions were reviewed, including when to seek urgent care.",
    "Results were discussed with the patient by telephone.",
    "The patient denies fever, chills, chest pain or shortness of breath.",
    "Current medications were reconciled and the list was updated.",
    "Follow up in the clinic in four to six weeks, sooner if symptoms worsen.",
    "Labs will be repeated before the next scheduled appointment.",
  ];

  /// <summary>Things a work log records.</summary>
  public static IReadOnlyList<string> WorkLogEntries { get; } =
  [
    "Replaced filter on air handling unit", "Checked backup job results", "Restocked loading dock supplies",
    "Updated firmware on badge readers", "Cleared paper jam in printer room", "Tested emergency lighting",
    "Rotated storage tapes to offsite box", "Answered supplier questions about the order", "Reviewed alarm panel log",
    "Adjusted thermostat schedule for the holiday",
  ];

  /// <summary>Words that make some file names long.</summary>
  public static IReadOnlyList<string> LongNameSuffixes { get; } =
  [
    "final-revised-for-approval-v3", "signed-scanned-copy-for-records", "draft-for-internal-review-only",
  ];
}