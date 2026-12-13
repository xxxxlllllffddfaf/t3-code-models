"""Exercise the installed client against an isolated, unconfigured t3 serve."""
import os
import signal
import subprocess
import sys
import tempfile
import time
from pathlib import Path


def main():
    with tempfile.TemporaryDirectory() as temp:
        base = Path(temp)
        cli = os.environ["T3_MODELS_CLI"]
        os.environ.update(HOME=temp, T3CODE_HOME=str(base / ".t3"),
                          XDG_CACHE_HOME=str(base / ".cache"), XDG_CONFIG_HOME=str(base / ".config"))
        sys.path.insert(0, "/usr/share/t3-code-models")
        import catalog
        proc = subprocess.Popen(
            [cli, "serve", "--host", "127.0.0.1", "--port", "3773", "--no-browser",
             "--base-dir", str(catalog.HOME)], cwd=base, start_new_session=True,
            # A T3 server can print a pairing link. Keep it out of CI logs.
            stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        try:
            deadline = time.monotonic() + 70
            while not (catalog.HOME / "userdata/server-runtime.json").is_file():
                if proc.poll() is not None or time.monotonic() > deadline:
                    raise RuntimeError("The isolated T3 server did not start")
                time.sleep(0.5)
            for fresh in (False, True):
                data = catalog.load(refresh=fresh)
                assert data["Live"] and not data["Warning"], "Local catalog query failed: " + data["Warning"]
                assert isinstance(data["Providers"], list)
                assert catalog.cached()["Providers"] == data["Providers"]
                print("T3 local protocol OK, refresh =", fresh, "providers =", len(data["Providers"]))
        finally:
            if proc.poll() is None:
                os.killpg(proc.pid, signal.SIGTERM)
                try:
                    proc.wait(timeout=8)
                except subprocess.TimeoutExpired:
                    os.killpg(proc.pid, signal.SIGKILL)
                    proc.wait()
        data = catalog.load()
        assert not data["Live"] and data["UpdatedUtc"]
        print("Offline cache OK")


if __name__ == "__main__":
    main()
