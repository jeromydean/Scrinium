namespace Scrinium.DocumentGenerator.Samples;

/// <summary>A lab test: its LOINC code, name, unit and adult reference range.</summary>
/// <param name="Loinc">The LOINC code.</param>
/// <param name="Name">The test's name.</param>
/// <param name="Unit">The unit.</param>
/// <param name="Low">The low end of the reference range.</param>
/// <param name="High">The high end of the reference range.</param>
public sealed record LabTest(string Loinc, string Name, string Unit, decimal Low, decimal High);