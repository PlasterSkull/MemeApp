using MemeApp.Apps.Mobile;

static void Check(bool value)
{
    if (!value) throw new Exception("Account link parsing test failed.");
}

var id = "test+id/=";
var token = "token+/= &%";
var link = $"https://example.test/confirm#userId={Uri.EscapeDataString(id)}&token={Uri.EscapeDataString(token)}";
Check(AccountLink.TryParse(link, out var actualId, out var actualToken) && actualId == id && actualToken == token);
Check(AccountLink.TryParse(link.Replace("/confirm", "/reset"), out _, out _));
foreach (var invalid in new[]
{
    "", "http://example.test/#userId=a&token=b", "https://u@example.test/#userId=a&token=b",
    "https://example.test/?userId=a&token=b", "https://example.test/#userId=a&token=b&token=c",
    "https://example.test/#userId=a&userId=b", "https://example.test/#userId=a&token=%ZZ",
    "https://example.test/#userId=a&token=%0A", "https://example.test/#userId=a&token=",
    "https://example.test/#userId=a&token=" + new string('x', 17000),
})
{
    Check(!AccountLink.TryParse(invalid, out var badId, out var badToken) && badId == "" && badToken == "");
}
Console.WriteLine("Account link parsing passed.");
