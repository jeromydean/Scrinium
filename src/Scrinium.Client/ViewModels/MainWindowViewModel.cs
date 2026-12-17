using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Options;

namespace Scrinium.Client.ViewModels;

/// <summary>The main window: shows the API's address and whether it can be reached.</summary>
public sealed partial class MainWindowViewModel : ObservableObject
{
  private readonly IScriniumApiClient _apiClient;

  public MainWindowViewModel(IScriniumApiClient apiClient, IOptions<ScriniumClientOptions> options)
  {
    ArgumentNullException.ThrowIfNull(apiClient);
    ArgumentNullException.ThrowIfNull(options);
    _apiClient = apiClient;
    ApiBaseUrl = options.Value.ApiBaseUrl.ToString();
  }

  /// <summary>The API's base address.</summary>
  public string ApiBaseUrl { get; }

  /// <summary>The result of the last check, or <c>null</c> while none has finished.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(StatusText))]
  public partial ApiStatus? Status { get; private set; }

  /// <summary><c>true</c> while a check is running.</summary>
  [ObservableProperty]
  public partial bool IsChecking { get; private set; }

  /// <summary>One sentence describing <see cref="Status"/>.</summary>
  public string StatusText => Describe(Status, ApiBaseUrl);

  /// <summary>Returns the sentence shown for a status.</summary>
  /// <param name="status">The status, or <c>null</c> while checking.</param>
  /// <param name="apiBaseUrl">The API's base address.</param>
  public static string Describe(ApiStatus? status, string apiBaseUrl) => status switch
  {
    null => $"Checking the API at {apiBaseUrl}...",
    ApiStatus.Reachable => $"API reachable at {apiBaseUrl}.",
    ApiStatus.SignInRequired => $"API reachable at {apiBaseUrl} (sign-in required).",
    ApiStatus.Error => $"The API at {apiBaseUrl} answered with an error.",
    ApiStatus.Unreachable => $"The API at {apiBaseUrl} cannot be reached. Is it running?",
    _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown API status."),
  };

  [RelayCommand]
  private async Task CheckApiAsync(CancellationToken ct)
  {
    IsChecking = true;
    Status = null;
    try
    {
      Status = await _apiClient.ProbeAsync(ct);
    }
    finally
    {
      IsChecking = false;
    }
  }
}