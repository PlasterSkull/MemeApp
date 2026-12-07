"""Synthetic-only HTTP checks against an already-running isolated local host."""
import concurrent.futures
import http.cookiejar
import re
import secrets
import urllib.error
import urllib.parse
import urllib.request

BASE = "http://127.0.0.1:5188"
ORIGIN = BASE


def client():
    return urllib.request.build_opener(urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()))


def request(opener, path, data=None, headers=None):
    head = dict(headers or {})
    if data is not None:
        head.setdefault("Origin", ORIGIN)
        body = urllib.parse.urlencode(data).encode()
    else:
        body = None
    try:
        with opener.open(urllib.request.Request(BASE + path, data=body, headers=head), timeout=10) as response:
            return response.status, response.read().decode("utf-8")
    except urllib.error.HTTPError as error:
        return error.code, error.read().decode("utf-8")


def token(page):
    return re.search(r'name="__RequestVerificationToken" value="([^"]+)"', page).group(1)


def form(csrf, **fields):
    return {"__RequestVerificationToken": csrf, **fields}


def expect(condition, message):
    if not condition:
        raise AssertionError(message)
    print("PASS:", message)


def main():
    a, b = client(), client()
    status, page_a = request(a, "/_synthetic")
    expect(status == 200 and "DEVELOPMENT ONLY" in page_a, "local synthetic page")
    _, page_b = request(b, "/_synthetic")
    ta, tb = token(page_a), token(page_b)
    email = "test-" + secrets.token_hex(6) + "@example.invalid"
    payload = form(ta, email=email)
    expect(request(a, "/_synthetic/request", payload, {"Origin": "https://evil.invalid"})[0] == 403,
           "hostile origin rejected")
    expect(request(a, "/_synthetic/request", payload, {"Host": "evil.invalid"})[0] == 403,
           "hostile host rejected")
    expect(request(a, "/_synthetic/request", {"email": email})[0] == 403, "missing CSRF rejected")
    _, bad = request(a, "/_synthetic/request", form(ta, email="real@example.com"))
    expect("ending in .invalid" in bad, "real-domain address rejected")
    _, issued = request(a, "/_synthetic/request", payload)
    code = re.search(re.escape(email) + r": ([A-F0-9]{32})", issued).group(1)
    expect(code not in request(b, "/_synthetic")[1], "mailbox isolated from second browser")
    complete_b = form(tb, email=email, code=code, login="other_user", password="synthetic-password-b")
    expect("Invalid, expired" in request(b, "/_synthetic/complete", complete_b)[1], "foreign session cannot consume")
    expect("Invalid, expired" in request(a, "/_synthetic/complete",
           form(ta, email=email, code="0" * 32, login="wrong_code", password="synthetic-password-a"))[1],
           "wrong code rejected")
    expect(code in request(a, "/_synthetic")[1], "invalid attempts do not consume")

    login_prefix = "race_" + secrets.token_hex(4) + "_"

    def finish(index):
        return request(a, "/_synthetic/complete",
                       form(ta, email=email, code=code, login=login_prefix + str(index),
                            password="synthetic-password-a"))[1]

    with concurrent.futures.ThreadPoolExecutor(max_workers=2) as pool:
        results = list(pool.map(finish, range(2)))
    expect(sum("Synthetic account created" in result for result in results) == 1, "race has exactly one winner")
    expect(sum("Invalid, expired" in result for result in results) == 1, "race loser rejected")
    expect("Invalid, expired" in finish(3), "replay rejected")
    expect(code not in request(a, "/_synthetic")[1], "consumed code removed from mailbox")
    winner = results.index(next(result for result in results if "Synthetic account created" in result))
    email2 = "test-" + secrets.token_hex(6) + "@example.invalid"
    _, issued2 = request(b, "/_synthetic/request", form(tb, email=email2))
    code2 = re.search(re.escape(email2) + r": ([A-F0-9]{32})", issued2).group(1)
    password = "synthetic-password-conflict"
    _, conflict = request(b, "/_synthetic/complete", form(
        tb, email=email2, code=code2, login=login_prefix + str(winner), password=password))
    expect("already in use" in conflict and code2 in conflict, "duplicate login rolls back consumption")
    expect(password not in conflict, "password not echoed")
    _, success = request(b, "/_synthetic/complete", form(
        tb, email=email2, code=code2, login="retry_" + secrets.token_hex(4), password=password))
    expect("Synthetic account created" in success, "valid code can be retried after conflict")


if __name__ == "__main__":
    main()
