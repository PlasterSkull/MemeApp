namespace MemeApp.Apps.UI.Core.App;

public sealed class BrowserLaunch(IExternalBrowser browser)
{
    public async Task<bool> TryOpenAsync(Uri uri)
    {
        try
        {
            return await browser.OpenAsync(uri);
        }
        catch (Exception)
        {
            return false;
        }
    }
}
