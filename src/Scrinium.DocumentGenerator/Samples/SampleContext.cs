namespace Scrinium.DocumentGenerator.Samples;

/// <summary>
/// What the documents of one bundle group share: the date, the two business parties, the people, and for medical
/// documents the patient, clinic and clinician. Built from the group's first number, so every member gets the same.
/// </summary>
/// <param name="Date">The group's date; each document is dated on or a few days after it.</param>
/// <param name="Issuer">The company that issues the business documents.</param>
/// <param name="IssuerAddress">The issuer's street address.</param>
/// <param name="IssuerCity">The issuer's city line.</param>
/// <param name="IssuerPhone">The issuer's phone number.</param>
/// <param name="Customer">The other party.</param>
/// <param name="CustomerAddress">The customer's street address.</param>
/// <param name="CustomerCity">The customer's city line.</param>
/// <param name="Contact">The contact person at the customer.</param>
/// <param name="ContactEmail">The contact's e-mail address.</param>
/// <param name="Author">Who wrote the business documents.</param>
/// <param name="GroupReference">The reference the group's documents share (e.g. the purchase order number).</param>
/// <param name="Patient">The patient of medical documents, or <c>null</c>.</param>
/// <param name="Clinic">The clinic of medical documents.</param>
/// <param name="ClinicAddress">The clinic's street address.</param>
/// <param name="ClinicCity">The clinic's city line.</param>
/// <param name="Clinician">The clinician who wrote the medical documents.</param>
/// <param name="Uploader">Who uploads the group's documents.</param>
public sealed record SampleContext(
  DateTime Date,
  string Issuer,
  string IssuerAddress,
  string IssuerCity,
  string IssuerPhone,
  string Customer,
  string CustomerAddress,
  string CustomerCity,
  string Contact,
  string ContactEmail,
  string Author,
  string GroupReference,
  SamplePatient? Patient,
  string Clinic,
  string ClinicAddress,
  string ClinicCity,
  string Clinician,
  SampleUploader Uploader);