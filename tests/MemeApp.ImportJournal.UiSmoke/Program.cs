using System.Net;
using MemeApp.Apps.Mobile.Components.Pages;
using MemeApp.Sync;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
var entry = new ImportJournalEntry(Guid.NewGuid().ToString("N"), new ImportIntent("file", "test.png", new()), null, true, true);

async Task<string> Render(ImportJournalEntry item, bool imported) => await renderer.Dispatcher.InvokeAsync(async () =>
{
    var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
    {
        [nameof(ImportJournalStatus.Entry)] = item,
        [nameof(ImportJournalStatus.Imported)] = imported,
    });
    return WebUtility.HtmlDecode((await renderer.RenderComponentAsync<ImportJournalStatus>(parameters)).ToHtmlString());
});

var completed = await Render(entry, true);
if (!completed.Contains("импортирован (подтверждено локальной квитанцией)") || completed.Contains("Восстановить"))
    throw new Exception("Completed status is incorrect");
var recoverable = await Render(entry, false);
if (!recoverable.Contains("полная копия, доступна для восстановления") || !recoverable.Contains("Восстановить") || recoverable.Contains("импортирован"))
    throw new Exception("Recoverable status is incorrect");
var partial = await Render(entry with { IsStaged = false }, false);
if (!partial.Contains("неполная или повреждённая запись") || partial.Contains("Восстановить"))
    throw new Exception("Partial status is incorrect");
Console.WriteLine("Import journal UI rendering smoke passed.");
