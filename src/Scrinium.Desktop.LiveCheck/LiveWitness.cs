using Scrinium.Client;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.LiveCheck;

/// <summary>
/// A second dev user, signed in on their own API client, whose view of a document a check confirms
/// (SEC-1: who can see a document after its access changes).
/// </summary>
/// <param name="UserName">The witness's user name (<c>preferred_username</c>), also their e-mail's local part in the dev realm.</param>
/// <param name="ApiClient">The witness's API client.</param>
/// <param name="ViewModel">
/// A main window view model on the witness's own services, for a check that shows a second window
/// signed in as the witness (ADMIN-1: the System status pages as an administrator).
/// </param>
public sealed record LiveWitness(string UserName, IScriniumApiClient ApiClient, MainWindowViewModel ViewModel);