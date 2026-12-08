"""Verify disabled-by-default and fail-closed startup using only owned child processes."""
import os
import socket
import subprocess
import time
import urllib.error
import urllib.request

DLL = "src/dotnet/Apps/MemeApp.Apps.ServerHost/bin/Debug/net10.0/MemeApp.Apps.ServerHost.dll"
base = os.environ.copy()
base["DOTNET_GENERATE_ASPNET_CERTIFICATE"] = "false"
base["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1"
base.pop("SyntheticRegistration__Enabled", None)
base.pop("ASPNETCORE_URLS", None)
base.pop("URLS", None)
base["ASPNETCORE_ENVIRONMENT"] = "Development"


def run(env):
    return subprocess.Popen(["dotnet", DLL], env=env, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)


def wait_port(process, port):
    deadline = time.monotonic() + 10
    while time.monotonic() < deadline:
        if process.poll() is not None:
            raise AssertionError("host exited before listening")
        try:
            with socket.create_connection(("127.0.0.1", port), timeout=.2):
                if os.name != "nt":
                    raise AssertionError("listener ownership verification implemented only for Windows")
                lines = subprocess.check_output(["netstat", "-ano", "-p", "tcp"], text=True).splitlines()
                if not any(len(parts := line.split()) == 5 and parts[1] == f"127.0.0.1:{port}"
                           and parts[3] == "LISTENING" and parts[4] == str(process.pid) for line in lines):
                    raise AssertionError("listener does not belong to child")
                return
        except OSError:
            time.sleep(.1)
    raise AssertionError("host did not start")


with socket.socket() as sock:
    sock.bind(("127.0.0.1", 0))
    port = sock.getsockname()[1]
env = dict(base, ASPNETCORE_URLS="http://127.0.0.1:" + str(port))
host = run(env)
try:
    wait_port(host, port)
    try:
        urllib.request.urlopen("http://127.0.0.1:" + str(port) + "/_synthetic", timeout=5)
        raise AssertionError("synthetic endpoint enabled by default")
    except urllib.error.HTTPError as error:
        assert error.code == 404, error.code
    print("PASS: synthetic endpoint unavailable by default")
finally:
    host.terminate()
    host.wait(timeout=10)

for label, changes in [
    ("Production environment", {"SyntheticRegistration__Enabled": "true", "ASPNETCORE_ENVIRONMENT": "Production"}),
    ("external URL configuration", {"SyntheticRegistration__Enabled": "true", "ASPNETCORE_URLS": "http://0.0.0.0:1"}),
    ("configured Kestrel endpoints", {"SyntheticRegistration__Enabled": "true", "Kestrel__Endpoints__bad__Url": "http://0.0.0.0:1"}),
]:
    host = run(dict(base, **changes))
    try:
        code = host.wait(timeout=10)
        assert code != 0, label
        print("PASS: fail closed for", label)
    finally:
        if host.poll() is None:
            host.terminate()
            host.wait(timeout=10)

print("PASS: DOTNET_GENERATE_ASPNET_CERTIFICATE inherited as", base["DOTNET_GENERATE_ASPNET_CERTIFICATE"])
