using System.Net;

namespace MemeApp.Apps.UI.Core.App;

// Presentation only. This is intentionally not an authentication UI.
public static class SyntheticRegistrationPage
{
    public static string Render(string token, string message, string mailbox)
    {
        string t = WebUtility.HtmlEncode(token);
        string m = WebUtility.HtmlEncode(message);
        string b = WebUtility.HtmlEncode(mailbox);
        return $$"""
            <!doctype html><html lang="en"><head><meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>Synthetic registration — Development only</title></head><body>
            <main><h1>Synthetic registration — DEVELOPMENT ONLY</h1>
            <p>Use invented .invalid addresses and invented passwords only. No real mail is sent.
            This mailbox does not prove email ownership. Accounts disappear when the server stops.</p>
            <p role="status">{{m}}</p>
            <h2>1. Request a synthetic code</h2>
            <form method="post" action="/_synthetic/request">
            <input type="hidden" name="__RequestVerificationToken" value="{{t}}">
            <label>Email <input name="email" type="email" required autocomplete="off"></label>
            <button type="submit">Request code</button></form>
            <h2>2. This browser's synthetic mailbox</h2><pre>{{b}}</pre>
            <h2>3. Complete registration</h2>
            <form method="post" action="/_synthetic/complete">
            <input type="hidden" name="__RequestVerificationToken" value="{{t}}">
            <label>Email <input name="email" type="email" required autocomplete="off"></label><br>
            <label>Code <input name="code" required autocomplete="off"></label><br>
            <label>New synthetic login <input name="login" required autocomplete="off"></label><br>
            <label>New synthetic password <input name="password" type="password" required autocomplete="new-password"></label><br>
            <button type="submit">Create synthetic account</button></form>
            </main></body></html>
            """;
    }
}
