namespace MemeApp.Apps.UI.Core.App;

// The registration URL and platform adapter belong to a future change.
public interface IExternalBrowser
{
    Task<bool> OpenAsync(Uri uri);
}
