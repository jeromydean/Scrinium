namespace Scrinium.Ingestion.Rendering;

/// <summary>The exit codes of the processing worker's <c>render</c> command.</summary>
public static class RenderExitCodes
{
  /// <summary>Rendered; the manifest lists the files.</summary>
  public const int Rendered = 0;

  /// <summary>The command line or the request file is wrong.</summary>
  public const int BadArguments = 1;

  /// <summary>Rendering failed unexpectedly; trying again may help.</summary>
  public const int Failed = 2;

  /// <summary>The file can't be rendered and trying again won't help; the manifest holds the reason.</summary>
  public const int Rejected = 3;
}