using Microsoft.Extensions.Options;

namespace Scrinium.API.Authentication;

/// <summary>Runs <see cref="ScriniumAuthenticationValidation"/> for the options system (checked at startup).</summary>
public sealed class ScriniumAuthenticationOptionsValidator : IValidateOptions<ScriniumAuthenticationOptions>
{
  /// <inheritdoc />
  public ValidateOptionsResult Validate(string? name, ScriniumAuthenticationOptions options)
  {
    IReadOnlyList<string> errors = ScriniumAuthenticationValidation.Validate(options);
    return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
  }
}