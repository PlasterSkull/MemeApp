# Experimental disposable candidate

Not production-ready. Only loopback binding and synthetic disposable data are allowed.
This host has no production security review and must not be used for real accounts or
private data. Other local processes can connect to it. Account messages are written
as **unencrypted** JSON files in the disposable root, never sent to a mail provider.
No landing pages, durable mail queue, production rate limits or migration strategy exist.

Run with `--acknowledge-experimental-host` and these environment variables prefixed
`MEMEAPP_CANDIDATE_`:

* `DATA_DIR`: existing absolute empty directory, or one previously marked by this host.
  Keys, mailbox, and databases are stored beneath it. Never select valuable data.
* `BIND_ADDRESS`, `PORT`: explicit loopback IP and port.
* `TLS_PFX`, `TLS_PASSWORD`: path and password of a synthetic test PFX.
* `DATA_PROTECTION_PFX`, `DATA_PROTECTION_PASSWORD`: path and password of a synthetic
  RSA test PFX used to encrypt the persisted data-protection key ring.

The host ignores ASP.NET URL defaults and config sources. It checks certificate dates
and private-key presence, not trust or hostname. Protect the test directory from other
users; the marker and process lock are not security boundaries. The test data is not
automatically deleted. This host is not a recipe for a public deployment.
