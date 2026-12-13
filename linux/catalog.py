"""Local catalog for the Linux client. The T3 CLI owns authentication."""
import json
import os
import re
import shutil
import socket
import subprocess
import tempfile
import time
from contextlib import contextmanager
from datetime import datetime, timezone
from pathlib import Path
from urllib.parse import urlsplit


def _directory(variable, default):
    path = Path(os.environ.get(variable, "")).expanduser()
    return (path if path.is_absolute() else default) / "t3-code-models"


HOME = Path(os.environ.get("T3CODE_HOME") or Path.home() / ".t3").expanduser().absolute()
CACHE = _directory("XDG_CACHE_HOME", Path.home() / ".cache") / "catalog.json"
PREFERENCES = _directory("XDG_CONFIG_HOME", Path.home() / ".config") / "preferences.json"
MAX_BYTES = 16 * 1024 * 1024


def _read(path):
    if path.stat().st_size > MAX_BYTES:
        raise ValueError("File too large")
    return json.loads(path.read_text(encoding="utf-8-sig"))


def _save(path, value):
    path.parent.mkdir(parents=True, exist_ok=True, mode=0o700)
    handle, tmp = tempfile.mkstemp(dir=path.parent, prefix=".tmp-")
    try:
        with os.fdopen(handle, "w", encoding="utf-8") as file:
            json.dump(value, file, ensure_ascii=False)
            file.flush()
            os.fsync(file.fileno())
        os.replace(tmp, path)
    finally:
        Path(tmp).unlink(missing_ok=True)


def read_preferences():
    try:
        p = _read(PREFERENCES)
        if (isinstance(p, dict) and isinstance(p.get("table"), bool)
                and p.get("sort") in range(4) and isinstance(p.get("stars"), list)
                and all(isinstance(s, str) for s in p["stars"])):
            return {k: p[k] for k in ("table", "sort", "stars")}
    except (OSError, ValueError, RecursionError):
        pass
    return {"table": False, "sort": 0, "stars": []}


def save_preferences(prefs):
    _save(PREFERENCES, {k: prefs[k] for k in ("table", "sort", "stars")})


def cached():
    try:
        data = _read(CACHE)
        datetime.fromisoformat(data["UpdatedUtc"])
        if not isinstance(data["Providers"], list):
            return None
        for provider in data["Providers"]:
            if (not all(isinstance(provider[k], str) for k in ("Id", "Name", "Driver", "Version", "Status"))
                    or not isinstance(provider["Enabled"], bool) or not isinstance(provider["Models"], list)):
                return None
            for m in provider["Models"]:
                if (not all(isinstance(m[k], str) for k in ("Name", "Id"))
                        or not isinstance(m["Reasoning"], list) or not all(isinstance(v, str) for v in m["Reasoning"])):
                    return None
        return dict(data, Live=False, Warning="")
    except (ValueError, KeyError, TypeError, RecursionError, OSError):
        return None


def _cli():
    # A launcher installed by the desktop app also works outside a login shell.
    override = os.environ.get("T3_MODELS_CLI")
    if override:
        candidates = [Path(override).expanduser()]
    else:
        candidates = [HOME / "bin/t3", Path.home() / ".local/bin/t3"]
        found = shutil.which("t3")
        if found:
            candidates.append(Path(found))
    for path in candidates:
        if path.is_absolute() and path.is_file() and os.access(path, os.X_OK):
            return str(path)
    raise RuntimeError("Включите команду t3 в настройках T3 Code, в разделе «О приложении».")


def open_t3():
    try:
        subprocess.Popen([_cli(), "app"], stdin=subprocess.DEVNULL,
                         stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                         cwd=Path.home(), start_new_session=True)
    except OSError:
        raise RuntimeError("Не удалось запустить T3 Code.") from None


def _session(executable, action, *options):
    result = subprocess.run(
        [executable, "auth", "session", action, "--base-dir", str(HOME), *options],
        stdin=subprocess.DEVNULL, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, timeout=30)
    if result.returncode:
        raise RuntimeError("T3 Code не смог открыть или закрыть локальный сеанс.")
    return result.stdout.decode("utf-8-sig")


def _port():
    origin = urlsplit(_read(HOME / "userdata/server-runtime.json")["origin"])
    if (origin.scheme != "http" or origin.hostname not in ("localhost", "127.0.0.1")
            or origin.username is not None or origin.password is not None or not origin.port
            or origin.path not in ("", "/") or origin.query or origin.fragment):
        raise ValueError("Only a local T3 server is supported")
    return origin.port


@contextmanager
def _connection(exe, warnings):
    try:
        import websocket
        from websocket import create_connection
    except ImportError:
        raise RuntimeError("Установите python3-websocket (websocket-client).") from None
    port = _port()
    # Open a loopback socket directly. Do not send the local session to a proxy
    # or follow an HTTP redirect to another destination.
    with socket.create_connection(("127.0.0.1", port), timeout=5) as local:
        grant = json.loads(_session(exe, "issue", "--ttl", "2m", "--label", "T3 Code Models",
                                    "--scope", "orchestration:read", "--scope", "providers:manage", "--json"))
        session = grant.get("session") or {}
        session_id = grant.get("sessionId") or grant.get("id") or session.get("sessionId") or session.get("id")
        if not session_id or not re.fullmatch(r"[a-zA-Z0-9_][a-zA-Z0-9_:.-]*", session_id):
            raise ValueError("Bad session")
        try:
            token = grant.get("token") or grant["accessToken"]
            if not token or "\n" in token or "\r" in token:
                raise ValueError("Bad local authentication")
            ws = create_connection("ws://127.0.0.1:%s/ws?orchestrationProtocol=2" % port,
                                   socket=local, timeout=50, redirect_limit=0,
                                   http_no_proxy=["127.0.0.1", "localhost"],
                                   header=["Authorization: Bearer " + token])
            try:
                if ws.getstatus() != 101:
                    raise ValueError("WebSocket request refused")
                yield ws
            finally:
                ws.close(timeout=1)
        finally:
            try:
                _session(exe, "revoke", session_id)
            except Exception:
                warnings.append("Временный сеанс T3 истечёт через две минуты.")


def _request(ws, index, instance=None):
    payload = {"refreshModels": instance is not None}
    if instance is not None:
        payload.update(instanceId=instance, fresh=True)
    ws.send(json.dumps({"_tag": "Request", "id": str(index), "tag": "server.refreshProviders",
                        "payload": payload, "headers": []}))
    deadline = time.monotonic() + 50
    while time.monotonic() < deadline:
        ws.settimeout(max(0.1, deadline - time.monotonic()))
        raw = ws.recv()
        if not raw or len(raw) > MAX_BYTES:
            raise OSError("Invalid local reply")
        decoded = json.loads(raw)
        for msg in decoded if isinstance(decoded, list) else [decoded]:
            if msg.get("_tag") == "Ping":
                ws.send('{"_tag":"Pong"}')
            if msg.get("_tag") != "Exit" or str(msg.get("requestId")) != str(index):
                continue
            if msg["exit"].get("_tag") != "Success":
                raise ValueError("RPC rejected")
            providers = msg["exit"]["value"]["providers"]
            if not isinstance(providers, list):
                raise ValueError("Invalid provider list")
            return providers
    raise TimeoutError()


def _text(data, *keys):
    for k in keys:
        v = data.get(k)
        if isinstance(v, str) and v.strip():
            return v
    return ""


def _provider(data):
    instance = _text(data, "instanceId")
    if not instance:
        raise ValueError("Missing provider identifier")
    enabled = data.get("enabled") is True
    status = _text(data, "status") or "unavailable"
    if not enabled:
        status = "disabled"
    elif (data.get("auth") or {}).get("status") == "unauthenticated":
        status = "unauthenticated"
    models = []
    for model in data.get("models") or []:
        slug = _text(model, "slug", "id")
        if not slug:
            continue
        levels = []
        for field in (model.get("capabilities") or {}).get("optionDescriptors") or []:
            if field.get("role") == "reasoning" or field.get("id") in ("thought_level", "effort", "reasoningEffort"):
                for option in field.get("options") or []:
                    level = _text(option, "id")
                    if level and level not in levels:
                        levels.append(level)
        models.append(dict(Id=slug, Name=_text(model, "name") or slug, Reasoning=levels))
    return dict(Id=instance, Name=_text(data, "displayName", "name") or instance,
                Driver=_text(data, "driver") or instance, Status=status, Enabled=enabled,
                Version=_text(data, "version"), Models=models)


def _fetch(ws, refresh, warnings):
    raw = _request(ws, 1)
    providers = [_provider(p) for p in raw]
    if refresh:
        for i, row in enumerate(raw):
            p = providers[i]
            if not (p["Enabled"] and row.get("installed") and (row.get("auth") or {}).get("status") == "authenticated"):
                continue
            try:
                reply = _request(ws, i + 2, p["Id"])
                providers[i] = _provider(next(x for x in reply if x.get("instanceId") == p["Id"]))
            except Exception:
                warnings.append("Не удалось обновить " + p["Name"] + ".")
    return providers


def load(refresh=False):
    warnings = []
    try:
        with _connection(_cli(), warnings) as ws:
            providers = _fetch(ws, refresh, warnings)
        updated = datetime.now(timezone.utc).isoformat()
        try:
            _save(CACHE, {"Providers": providers, "UpdatedUtc": updated})
        except OSError:
            warnings.append("Не удалось записать копию каталога.")
        return dict(Providers=providers, Live=True, Warning=" ".join(warnings), UpdatedUtc=updated)
    except Exception as exc:
        data = cached() or dict(Providers=[], Live=False, UpdatedUtc="")
        if data["UpdatedUtc"]:
            warnings.append("Показана сохранённая копия.")
        warnings.append(str(exc) if type(exc) is RuntimeError else
                        "Нет связи с T3 Code. Откройте приложение и обновите каталог.")
        data["Warning"] = " ".join(warnings)
        return data
