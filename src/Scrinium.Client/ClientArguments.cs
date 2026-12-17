namespace Scrinium.Client;

/// <summary>Reads the client's command-line arguments.</summary>
public static class ClientArguments
{
  /// <summary>The option that sets the API address, e.g. <c>--api-url http://localhost:5233</c>.</summary>
  public const string ApiUrlOption = "--api-url";

  /// <summary>
  /// Returns the API base address from <c>--api-url</c>, or
  /// <see cref="ScriniumClientOptions.DefaultApiBaseUrl"/> without it. Other arguments are ignored.
  /// </summary>
  /// <param name="args">The command-line arguments.</param>
  /// <returns>The API base address, ending with <c>/</c>.</returns>
  /// <exception cref="ArgumentNullException"><paramref name="args"/> is null.</exception>
  /// <exception cref="ArgumentException"><c>--api-url</c> has no value, or the value is not an absolute http or https URL.</exception>
  public static Uri Parse(string[] args)
  {
    ArgumentNullException.ThrowIfNull(args);

    int index = Array.FindIndex(args, a => string.Equals(a, ApiUrlOption, StringComparison.OrdinalIgnoreCase));
    if (index < 0)
    {
      return ScriniumClientOptions.DefaultApiBaseUrl;
    }

    if (index + 1 >= args.Length || string.IsNullOrWhiteSpace(args[index + 1]))
    {
      throw new ArgumentException($"{ApiUrlOption} needs a URL.", nameof(args));
    }

    try
    {
      return BaseAddress.Create(args[index + 1]);
    }
    catch (ArgumentException ex)
    {
      throw new ArgumentException(ex.Message, nameof(args), ex);
    }
  }
}