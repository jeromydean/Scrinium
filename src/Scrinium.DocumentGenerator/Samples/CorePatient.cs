namespace Scrinium.DocumentGenerator.Samples;

/// <summary>One of the fixed core patients.</summary>
/// <param name="Index">1 to 12; the patient id is <c>SYN-MRN-</c> and the index in six digits.</param>
/// <param name="FirstName">The first name.</param>
/// <param name="LastName">The last name, unusual on purpose.</param>
/// <param name="BirthDate">The made-up birth date.</param>
/// <param name="Sex">F or M.</param>
public sealed record CorePatient(int Index, string FirstName, string LastName, DateOnly BirthDate, string Sex);