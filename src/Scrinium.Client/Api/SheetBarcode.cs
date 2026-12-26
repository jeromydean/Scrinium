namespace Scrinium.Client.Api;

/// <summary>A barcode on a page (ING-8).</summary>
/// <param name="Type">The type's API name, e.g. <c>code128</c> or <c>qr</c>.</param>
/// <param name="Value">The text it holds.</param>
public sealed record SheetBarcode(string Type, string Value);