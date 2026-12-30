namespace Scrinium.Core.Models;

/// <summary>How several picked tags combine (SEARCH-23).</summary>
public enum TagMatchMode
{
  /// <summary>A document with any of the tags matches. The API's default.</summary>
  Any,

  /// <summary>A document needs every one of the tags.</summary>
  All,
}